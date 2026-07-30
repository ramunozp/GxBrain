using System;
using System.Collections.Generic;
using System.Threading;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Envío de mensajes a la sesión opencode (noReply de contexto, prompt real del usuario) y
    // diagnóstico del historial acumulado de la sesión.
    public sealed partial class OpenCodeHttpClient
    {
        // DIAG: contador de inyecciones noReply por sesión opencode
        // Clave: opencodeSessionId → (cantidad de noReply, chars totales inyectados)
        private readonly Dictionary<string, (int count, long totalChars)> _noReplyStats =
            new Dictionary<string, (int, long)>(StringComparer.Ordinal);

        // DIAG: contador de mensajes PostMessage por sesión opencode
        private readonly Dictionary<string, int> _postMessageCount =
            new Dictionary<string, int>(StringComparer.Ordinal);

        // DIAG: sesión que tuvo respuesta vacía en turno anterior (para reset adaptativo)
        private readonly Dictionary<string, bool> _previousEmptyResponse =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        // Inyecta contexto como UserMessage silencioso (sin respuesta del LLM).
        private void SendNoReply(string opencodeSessionId, string content, string model, CancellationToken externalToken,
            int? timeoutSecondsOverride = null)
        {
            var (providerID, modelID) = SplitModel(model);

            // DIAG: trackear estadísticas de inyección por sesión
            lock (_sessionLock)
            {
                if (_noReplyStats.TryGetValue(opencodeSessionId, out var cur))
                    _noReplyStats[opencodeSessionId] = (cur.count + 1, cur.totalChars + content.Length);
                else
                    _noReplyStats[opencodeSessionId] = (1, content.Length);
                var stats = _noReplyStats[opencodeSessionId];
                Log.Warn($"[DIAG] noReply #{stats.count} a sesión '{opencodeSessionId}': " +
                         $"{content.Length} chars. Total acumulado en noReply: ~{stats.totalChars} chars " +
                         $"({stats.totalChars / 4} tokens aprox).");
            }

            var body = new JObject
            {
                ["noReply"] = true,
                ["model"]   = new JObject { ["providerID"] = providerID, ["modelID"] = modelID },
                ["parts"]   = new JArray { new JObject { ["type"] = "text", ["text"] = content } }
            };
            var url = $"{_serve.ServeUrl}session/{opencodeSessionId}/message";
            PostJson(url, body.ToString(Formatting.None), externalToken, timeoutSecondsOverride: timeoutSecondsOverride);
        }

        private string PostMessage(string opencodeSessionId, LlmRunOptions options, string promptText,
            CancellationToken externalToken)
        {
            var (providerID, modelID) = SplitModel(options.Model);

            var body = new JObject
            {
                ["model"] = new JObject
                {
                    ["providerID"] = providerID,
                    ["modelID"]    = modelID
                },
                ["parts"] = new JArray
                {
                    new JObject { ["type"] = "text", ["text"] = promptText }
                }
            };
            if (!string.IsNullOrWhiteSpace(options.AgentType))
                body["agent"] = options.AgentType;

            var url      = $"{_serve.ServeUrl}session/{opencodeSessionId}/message";
            var bodyJson = body.ToString(Formatting.None);
            var purposeTag = string.IsNullOrWhiteSpace(options.Purpose) ? "(sin-purpose)" : options.Purpose;
            Log.Info("[HTTPCLIENT:PostMessage] INICIO. Propósito=" + purposeTag +
                     " URL=" + url +
                     " Model=" + providerID + "/" + modelID +
                     " Agent=" + options.AgentType +
                     " PromptLen=" + promptText.Length);
            // Diagnóstico: antes solo quedaba el largo (PromptLen), nunca el contenido real — ante un
            // cuelgue no había forma de confirmar qué se mandó de verdad sin reconstruirlo a mano contra
            // el código. Logueamos el texto completo del prompt (no el JSON armado, para no repetir el
            // wrapper) siempre que se llama a /message, así queda la prueba exacta en el log de GxBrain.
            Log.Info("[HTTPCLIENT:PostMessage] Prompt completo enviado:\n" + promptText);

            // 'tag' viaja hasta PostJsonAsync para que la línea de WARN/ERROR de timeout (más abajo)
            // quede autoexplicativa — antes había que cruzarla a mano contra esta línea por proximidad,
            // y con llamadas concurrentes (chat + fases corriendo a la vez) ese cruce podía salir mal
            // (pasó de verdad, 2026-07-19: un timeout de una fase se atribuyó por error al modelo de
            // otra sesión de chat corriendo en paralelo).
            var tag = purposeTag + "|" + providerID + "/" + modelID;
            return PostJson(url, bodyJson, externalToken, tag, options.TimeoutSeconds);
        }

        // DIAG: estima el historial total acumulado de la sesión opencode
        private void EstimateSessionHistory(string opencodeSessionId, int dynamicCtxLen,
            int staticCtxLen, int promptLen)
        {
            long totalEstimated = promptLen; // prompt actual

            // noReply acumulados
            lock (_sessionLock)
            {
                if (_noReplyStats.TryGetValue(opencodeSessionId, out var norep))
                {
                    totalEstimated += norep.totalChars;
                    Log.Warn($"[DIAG] Sesión '{opencodeSessionId}': {norep.count} noReply inyectados " +
                             $"({norep.totalChars} chars totales)." +
                             $" StaticCtx={staticCtxLen} DynamicCtx={dynamicCtxLen}" +
                             $" Prompt={promptLen}.");
                }
                else
                {
                    Log.Warn($"[DIAG] Sesión '{opencodeSessionId}': primera inyección. " +
                             $"StaticCtx={staticCtxLen} DynamicCtx={dynamicCtxLen}" +
                             $" Prompt={promptLen}.");
                }

                if (_postMessageCount.TryGetValue(opencodeSessionId, out var pmCount))
                    _postMessageCount[opencodeSessionId] = pmCount + 1;
                else
                    _postMessageCount[opencodeSessionId] = 1;
                int turno = _postMessageCount[opencodeSessionId];

                // Historial estimado = noReply acumulado + (turnos anteriores * prompt_respuesta_promedio)
                // Aproximadamente cada turno previo pudo haber agregado ~2-5K de tool results + respuesta
                long estimadoPrevios = (turno - 1) * 5000; // estimación conservadora
                totalEstimated += estimadoPrevios;

                long estimadoTokens = totalEstimated / 4; // ~4 chars por token
                Log.Warn($"[DIAG] HISTORIAL ESTIMADO sesión '{opencodeSessionId}':" +
                         $" turno #{turno}," +
                         $" ~{totalEstimated} chars," +
                         $" ~{estimadoTokens} tokens." +
                         $" Límite típico modelo free: 8K-32K tokens." +
                         $" {(estimadoTokens > 32000 ? "*** EXCEDE LÍMITE TÍPICO ***" : "Dentro de rango")}");
            }
        }

        // Envía el mensaje y reintenta UNA vez si la sesión opencode no existe (serve reiniciado).
        private string PostMessageWithRetry(string opencodeSessionId, LlmRunOptions options, string promptText,
            CancellationToken externalToken)
        {
            try
            {
                return PostMessage(opencodeSessionId, options, promptText, externalToken);
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
            {
                Log.Warn($"[HttpClient] Sesión opencode '{opencodeSessionId}' no encontrada (serve reiniciado?). Invalidando y recreando...");
                InvalidateSession(options.SessionId);
                var newId = GetOrCreateSession(options, externalToken);
                Log.Info($"[HttpClient] Reintentando con nueva sesión opencode '{newId}'.");
                return PostMessage(newId, options, promptText, externalToken);
            }
        }
    }
}
