using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Core.Tones;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        private string GetLastUserPromptText()
        {
            if (_memory == null || string.IsNullOrEmpty(_chatSessionId)) return null;
            try
            {
                var last = _memory.GetRecentHistory(_chatSessionId, 1)?.FirstOrDefault();
                return string.IsNullOrWhiteSpace(last?.PromptText) ? null : last.PromptText.Trim();
            }
            catch (Exception ex) { Log.Warn("[GxBrain] GetLastUserPromptText: " + ex.Message); return null; }
        }

        // Bloque de continuidad para el '## Historial' que se manda en CADA prompt.
        //
        // Antes armaba esto concatenando los turnos crudos de _memory.GetRecentHistory (hasta 20,
        // texto completo de cada uno) — sin ningún tope, eso es lo que hacía crecer el prompt sin
        // límite a medida que la conversación avanzaba (bug real, verificado en log 2026-07-19: prompts
        // de 18-24K caracteres con turnos viejos —incluyendo errores de GeneXus completos— repetidos
        // tal cual en cada llamada nueva, correlacionado con respuestas de decenas de segundos a varios
        // minutos, y dos fallos totales por timeout).
        //
        // Pedido explícito del usuario: no reemplazar eso por un corte de caracteres/turnos nuestro
        // (perder información así es inaceptable). En su lugar, usar el resumen que
        // FireBackgroundTurnSummary va compactando con el LLM turno a turno (sin límite de longitud
        // impuesto por código, el propio modelo decide qué conservar) — mismo mecanismo que ya existía
        // para sobrevivir al reset de la sesión de opencode, ahora también fuente del Historial.
        // Si todavía no hay resumen (sesión nueva, primer turno), cae al último prompt persistido solo
        // como continuidad mínima.
        private string BuildRecentHistoryBlock()
        {
            if (_llmClient != null)
            {
                var summary = _llmClient.GetSessionSummary(_chatSessionId);
                if (!string.IsNullOrWhiteSpace(summary)) return summary.Trim();
            }

            var lastPrompt = GetLastUserPromptText();
            return string.IsNullOrWhiteSpace(lastPrompt) ? null : "Usuario: " + lastPrompt;
        }

        // Guarda un turno (pregunta + respuesta) en el historial de la sesión persistente.
        // tokensIn/tokensOut/costUsd/cyclesUsed: estadísticas de uso del LLM (BudgetManager) — 0/null
        // cuando el turno no vino de una llamada real al LLM (caché, error, mensaje de estado, etc.).
        private void SaveHistory(string prompt, string response, string actionsJson = null,
            int tokensIn = 0, int tokensOut = 0, decimal costUsd = 0m, int? cyclesUsed = null)
        {
            if (_memory == null || string.IsNullOrEmpty(_chatSessionId)) return;
            try
            {
                _memory.SavePrompt(_chatSessionId, new PromptEntry
                {
                    PromptText   = prompt ?? string.Empty,
                    ResponseText = response ?? string.Empty,
                    ActionsJson  = actionsJson,
                    TokensIn     = tokensIn,
                    TokensOut    = tokensOut,
                    CostUsd      = costUsd,
                    CyclesUsed   = cyclesUsed
                });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SaveHistory: " + ex.Message); }
        }

        // Uso acumulado (tokens/costo/ciclos) de la sesión actual, para mostrarlo en el panel como
        // total corrido (no solo el último turno). Best-effort: sin memoria persistente, no hay total.
        private UsageStats GetSessionUsageStats()
        {
            if (_memory == null || string.IsNullOrEmpty(_chatSessionId)) return null;
            try { return _memory.GetUsageStats(_chatSessionId); }
            catch (Exception ex) { Log.Warn("[GxBrain] GetSessionUsageStats: " + ex.Message); return null; }
        }

        // Arma el JSON que consume gxRestoreHistory: [{role:"user"|"assistant", text:"...", ts:"..."}],
        // cronológico. 'ts' es la fecha/hora REAL guardada (CreatedAt) — antes no se mandaba y el
        // front-end mostraba, para las tarjetas de plan restauradas, la hora ACTUAL (new Date()) en vez
        // de la real, y en la burbuja normal del mensaje no se mostraba ninguna fecha/hora (bug real
        // reportado 2026-07-16: "no continúa la última sesión" — el historial sí se restauraba, pero sin
        // fecha/hora visible se sentía como una sesión nueva).
        private static string BuildHistoryJson(System.Collections.Generic.IEnumerable<PromptEntry> entries)
        {
            if (entries == null) return null;
            var ordered = entries.OrderBy(e => e.CreatedAt).ToList();
            if (ordered.Count == 0) return null;

            var arr = new JArray();
            foreach (var e in ordered)
            {
                var ts = e.CreatedAt.ToString("dd/MM/yyyy HH:mm:ss");
                // Roles que entiende el front: 'u' = usuario, 'a' = asistente.
                if (!string.IsNullOrEmpty(e.PromptText))
                    arr.Add(new JObject { ["role"] = "u", ["text"] = e.PromptText, ["ts"] = ts });
                // Saneo: si la respuesta quedó guardada como envelope JSON crudo (sesiones viejas),
                // mostrar solo la explicación. Nunca se muestra JSON crudo en el chat.
                if (!string.IsNullOrEmpty(e.ResponseText))
                {
                    var obj = new JObject { ["role"] = "a", ["text"] = SanitizeHistoryText(e.ResponseText), ["ts"] = ts };
                    if (!string.IsNullOrEmpty(e.ActionsJson))
                        obj["aj"] = e.ActionsJson;
                    arr.Add(obj);
                }
            }
            return arr.Count > 0 ? arr.ToString(Formatting.None) : null;
        }

        // Corta cualquier bloque de instrucción interna (delimitado por "=== INSTRUCCIÓN INTERNA ===",
        // ver FormatProposedPhasesText/FormatAutoPhasesText) que haya quedado pegado en el texto.
        // Red de seguridad independiente del modelo: esas instrucciones viajan en el MISMO string que el
        // LLM debe relayar al usuario, con la consigna de no reproducirlas — pero confiar en que CUALQUIER
        // modelo obedezca esa consigna es frágil (más aún con modelos chicos/gratuitos). Esta función es
        // el único embudo por el que pasa todo texto antes de tocar el chat (respuesta directa, plan de
        // fases, historial cacheado, historial re-renderizado), así que cortar acá garantiza el filtrado
        // sin importar qué modelo generó el texto. NO tocar el texto que va de vuelta al LLM por MCP
        // (FormatProposedPhasesText/FormatAutoPhasesText se devuelven tal cual como resultado de tool call
        // — ahí la instrucción interna es necesaria para que el LLM sepa qué hacer).
        private static string StripInternalInstructionBlock(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var idx = text.IndexOf("INSTRUCCIÓN INTERNA", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return text;
            var markerStart = text.LastIndexOf("===", idx, StringComparison.Ordinal);
            var cut = markerStart >= 0 ? markerStart : idx;
            return text.Substring(0, cut).TrimEnd();
        }

        // Si el texto guardado es un envelope JSON (sesiones previas que quedaron crudas), devuelve solo
        // la explicación (explanation/Explanation, case-insensitive). Si no es JSON, devuelve el texto igual.
        private static string SanitizeHistoryText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            text = StripInternalInstructionBlock(text);
            var t = text.TrimStart();
            // Strip markdown code fences if present
            if (t.StartsWith("```"))
            {
                t = t.Substring(3);
                if (t.StartsWith("json")) t = t.Substring(4);
                t = t.TrimStart();
                var endIdx = t.LastIndexOf("```");
                if (endIdx >= 0) t = t.Substring(0, endIdx).TrimEnd();
            }
            // Si el LLM puso texto antes del JSON, extraer desde el primer {
            if (!t.StartsWith("{"))
            {
                var idx = t.IndexOf('{');
                if (idx >= 0) t = t.Substring(idx).TrimStart();
            }
            if (!t.StartsWith("{")) return text;
            try
            {
                var jo = JObject.Parse(t);
                foreach (var p in jo.Properties())
                {
                    if (string.Equals(p.Name, "explanation", StringComparison.OrdinalIgnoreCase) &&
                        p.Value != null && p.Value.Type != JTokenType.Null)
                    {
                        var expl = StripInternalInstructionBlock((string)p.Value);
                        return string.IsNullOrWhiteSpace(expl) ? text : expl;
                    }
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SanitizeHistoryText falló: " + ex.Message + " — text len=" + text.Length + " preview=" + (text.Length > 60 ? text.Substring(0, 60) : text)); }
            return text;
        }

        // Approve del PLAN (Chat). El plan YA fue validado/corregido en ProcessPrompt.
        // CREATE → ejecuta directo (sin diff). MODIFY/DELETE → muestra el diff; aplica solo al aprobar el diff.
    }
}
