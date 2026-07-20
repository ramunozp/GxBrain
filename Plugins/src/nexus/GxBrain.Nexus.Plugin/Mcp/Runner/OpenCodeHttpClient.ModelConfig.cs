using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Límites de contexto por modelo: consulta a opencode serve (config/providers) la ventana real
    // de tokens y deriva de ahí los presupuestos de inyección/reset usados por Run() y SendNoReply.
    public sealed partial class OpenCodeHttpClient
    {
        // Caché de límite de contexto real por modelo (tokens), consultado a opencode serve
        // (GET config/providers) — evita pedirlo de nuevo en cada Run() de la misma sesión de trabajo.
        private readonly System.Collections.Generic.Dictionary<string, long> _contextLimitCache =
            new System.Collections.Generic.Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        // Retorna límite de chars acumulados en noReply antes de resetear sesión: 3/4 de la
        // ventana de contexto real del modelo (deja lugar al resto de la conversación + salida).
        private long GetNoReplyLimit(string modelId)
        {
            var windowChars = GetModelContextTokens(modelId) * CharsPerToken;
            return windowChars * 3 / 4;
        }

        // Heurística ya usada en este archivo para estimar tokens desde chars (ver _noReplyStats).
        private const int CharsPerToken = 4;

        // Fallback SOLO si opencode serve no pudo responder qué ventana de contexto tiene el modelo
        // (endpoint caído, modelo no listado, etc.) — nunca es el valor "normal", es el piso de emergencia.
        private const long FallbackContextTokens = 8_000;

        // Presupuesto de chars para UNA inyección de contexto (static/dynamic/file) por noReply:
        // 1/4 de la ventana real del modelo, dejando lugar al resto de las inyecciones del mismo
        // turno, el historial de la sesión y la respuesta del modelo.
        private long GetContextInjectionCharBudget(string modelId)
        {
            var windowChars = GetModelContextTokens(modelId) * CharsPerToken;
            return windowChars / 4;
        }

        // Consulta la ventana de contexto REAL (en tokens) del modelo contra opencode serve
        // (GET config/providers, dato real del proveedor — ver docs.opencode.ai/docs/sdk, Model.limit.context).
        // Cacheada por modelo: un solo request HTTP por modelo por vida del proceso.
        private long GetModelContextTokens(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return FallbackContextTokens;

            lock (_sessionLock)
            {
                if (_contextLimitCache.TryGetValue(modelId, out var cached)) return cached;
            }

            long tokens;
            try
            {
                var (providerID, modelID) = SplitModel(modelId);
                var url  = $"{_serve.ServeUrl}config/providers";
                var json = GetJson(url);
                var obj  = JObject.Parse(json);

                var providers = obj["providers"] as JArray ?? new JArray();
                var provider = providers.FirstOrDefault(p =>
                    string.Equals((string)p["id"], providerID, StringComparison.OrdinalIgnoreCase));

                var contextToken = provider?["models"]?[modelID]?["limit"]?["context"];
                tokens = contextToken?.Value<long?>() ?? 0;

                if (tokens <= 0)
                {
                    Log.Warn($"[HttpClient] No encontré límite de contexto real para '{modelId}' en config/providers. Usando fallback de {FallbackContextTokens} tokens.");
                    tokens = FallbackContextTokens;
                }
                else
                {
                    Log.Info($"[HttpClient] Límite de contexto real para '{modelId}': {tokens} tokens (config/providers).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No pude consultar config/providers para '{modelId}': {ex.Message}. Usando fallback de {FallbackContextTokens} tokens.");
                tokens = FallbackContextTokens;
            }

            lock (_sessionLock) { _contextLimitCache[modelId] = tokens; }
            return tokens;
        }
    }
}
