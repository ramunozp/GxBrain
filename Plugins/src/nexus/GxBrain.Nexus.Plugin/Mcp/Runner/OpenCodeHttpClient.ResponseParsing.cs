using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Parseo de la respuesta cruda del LLM: envelope JSON con casing tolerante, extracción de
    // tool-calls desde texto/XML, y reparación de JSON mal formado (concatenación estilo JS,
    // saltos de línea sueltos dentro de strings). Ver OpenCodeHttpClient.cs para el transporte
    // HTTP y la gestión de sesión.
    public sealed partial class OpenCodeHttpClient
    {
        private static LlmResponse ParseResponse(string json)
        {
            Log.Info("[HTTPCLIENT:ParseResponse] JSON entrada (" + (json?.Length ?? 0) + " chars): " + json);
            if (string.IsNullOrWhiteSpace(json))
                return Empty("opencode no retornó contenido.");

            JObject obj;
            try { obj = JObject.Parse(json); }
            catch (Exception ex)
            {
                Log.Warn($"[HTTPCLIENT:ParseResponse] Respuesta no es JSON válido ({ex.Message}): " + json);
                return Empty("Respuesta no es JSON válido.");
            }

            // Extraer token usage antes de parsear partes (si opencode lo incluye)
            int     tokensIn  = 0;
            int     tokensOut = 0;
            decimal costUsd   = 0m;
            var usage = obj["usage"];
            if (usage != null)
            {
                tokensIn  = ReadIntAny(usage, "inputTokens", "input_tokens", "prompt_tokens", "promptTokens");
                tokensOut = ReadIntAny(usage, "outputTokens", "output_tokens", "completion_tokens", "completionTokens");
                costUsd   = ReadDecimalAny(usage, "cost", "cost_usd", "costUsd", "totalCost", "total_cost");
            }
            // fallback: algunos opencode sueltan usage a nivel raíz
            if (tokensIn == 0 && tokensOut == 0)
            {
                tokensIn  = ReadIntAny(obj, "inputTokens", "input_tokens", "prompt_tokens");
                tokensOut = ReadIntAny(obj, "outputTokens", "output_tokens", "completion_tokens");
                if (costUsd == 0m)
                    costUsd = ReadDecimalAny(obj, "cost", "cost_usd", "costUsd");
            }
            // fallback: structure nueva opencode (info.tokens.input / info.tokens.output)
            if (tokensIn == 0 && tokensOut == 0)
            {
                var infoTokens = obj["info"]?["tokens"];
                if (infoTokens != null)
                {
                    tokensIn  = ReadIntAny(infoTokens, "input");
                    tokensOut = ReadIntAny(infoTokens, "output");
                }
                if (costUsd == 0m)
                    costUsd = ReadDecimalAny(obj["info"], "cost", "cost_usd", "costUsd", "totalCost");
            }

            // "finish" != "stop" (ej. "unknown") con actions vacías = el modelo cortó la generación a
            // mitad de camino, no una conclusión real de "sin cambios". Bug real reproducido en vivo
            // (2026-07-28): con modelos free bajo turnos de varias tool-calls seguidas, el modelo
            // razona correctamente qué hacer pero nunca llega a emitir la acción — antes esto se
            // guardaba igual que "sin cambios que proponer". Ver Truncated en LlmResponse: lo consume
            // RunAgentWithWatchdog (GxBrainCoordinator.Agents.cs) para reintentar en vez de darlo por
            // bueno.
            var finishReason = obj["info"]?["finish"]?.ToString() ?? "";
            bool NotStopped() => !string.IsNullOrEmpty(finishReason) && !string.Equals(finishReason, "stop", StringComparison.OrdinalIgnoreCase);

            var parts   = obj["parts"] as JArray ?? new JArray();
            var textSb  = new StringBuilder();
            var actions = new List<ToolCallEntry>();

            foreach (var part in parts)
            {
                var type = part["type"]?.ToString();
                if (type == "text")
                {
                    var text = part["text"]?.ToString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        text = text.Replace("<system-reminder>", "").Replace("</system-reminder>", "");
                        textSb.Append(text);
                    }
                }
                else if (type == "tool-use" || type == "tool_use")
                {
                    var toolName = part["name"]?.ToString();
                    if (!string.IsNullOrEmpty(toolName))
                    {
                        var input = part["input"] as JObject;
                        var parameters = input?.ToObject<Dictionary<string, object>>()
                                         ?? new Dictionary<string, object>();
                        actions.Add(new ToolCallEntry { Tool = toolName, Parameters = parameters });
                        Log.Info("[HTTPCLIENT:ParseResponse] tool-use nativo detectado: " + toolName);
                    }
                }
            }

            var accumulated = textSb.ToString().Trim();
            Log.Info("[HTTPCLIENT:ParseResponse] Texto acumulado (" + accumulated.Length + " chars): " + accumulated);

            if (!string.IsNullOrEmpty(accumulated))
            {
                var jsonBlock = ExtractJsonBlock(accumulated, out var restAfterJson);
                if (jsonBlock != null)
                    jsonBlock = SanitizeJsonStringValues(CollapseStringConcatenation(jsonBlock));
                Log.Info("[HTTPCLIENT:ParseResponse] JsonBlock extraído: " + (jsonBlock != null ? jsonBlock : "(null)"));
                if (jsonBlock != null)
                {
                    try
                    {
                        var parsed = JsonConvert.DeserializeObject<LlmResponse>(jsonBlock);
                        if (parsed?.Explanation != null)
                        {
                            if ((parsed.Actions == null || parsed.Actions.Count == 0)
                                && !string.IsNullOrEmpty(parsed.Explanation))
                            {
                                var rescued = ExtractActionsFromText(parsed.Explanation);
                                if (rescued.Count > 0)
                                {
                                    Log.Warn("[HTTPCLIENT:ParseResponse] Actions extraídas de Explanation: " + rescued.Count + " acción(es). LLM no siguió el formato.");
                                    parsed.Actions = rescued;
                                }
                            }

                            if ((parsed.Actions == null || parsed.Actions.Count == 0)
                                && !string.IsNullOrWhiteSpace(restAfterJson))
                            {
                                var rest = restAfterJson.Trim();
                                if (rest.Length > 10)
                                {
                                    Log.Info("[HTTPCLIENT:ParseResponse] Markdown post-JSON detectado (" + rest.Length + " chars). Concatenando a explanation.");
                                    parsed.Explanation += "\n\n" + rest;
                                }
                            }

                            Log.Info("[HTTPCLIENT:ParseResponse] Respuesta parseada como LlmResponse JSON. Actions=" + (parsed.Actions?.Count ?? 0));
                            parsed.TokensIn  = tokensIn;
                            parsed.TokensOut = tokensOut;
                            parsed.CostUsd   = costUsd;

                            // Normalizar prefijo MCP en la puerta de entrada.
                            if (parsed.Actions != null)
                                foreach (var a in parsed.Actions)
                                    a.Tool = ToolNameNormalizer.Normalize(a.Tool);

                            parsed.Explanation    = FilterSystemReminder(parsed.Explanation);
                            parsed.Warning        = FilterSystemReminder(parsed.Warning);
                            parsed.NeedsKnowledge = FilterSystemReminder(parsed.NeedsKnowledge);
                            parsed.Truncated      = NotStopped() && (parsed.Actions == null || parsed.Actions.Count == 0);

                            return parsed;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("[HTTPCLIENT:ParseResponse] No era LlmResponse JSON: " + ex.Message);
                        // Salvataje tolerante a mayúsculas/minúsculas (explanation/Explanation, actions/Actions).
                        if (TrySalvageEnvelope(jsonBlock, tokensIn, tokensOut, costUsd, out var salvaged))
                        {
                            salvaged.Truncated = NotStopped() && !salvaged.HasActions;
                            return salvaged;
                        }

                        // Bug real, reproducido en vivo (2026-07-19): llamadas como 'thinking-phrases' le
                        // piden EXPLÍCITAMENTE al modelo "SOLO un array JSON de strings" — no un objeto
                        // {explanation, actions}. Cuando el modelo obedece bien y devuelve un array, esta
                        // rama caía (LlmResponse requiere objeto) y el fallback de más abajo usaba
                        // 'accumulated' (el texto CRUDO, con prosa/fences alrededor del array) en vez de
                        // 'jsonBlock' (el array ya aislado y limpio) — el llamador (EnsureThinkingPhrases)
                        // esperaba poder parsear Explanation directo como JSON array y fallaba con
                        // "Unexpected character... position 0" por la prosa sobrante. Si jsonBlock es JSON
                        // válido (aunque no sea un objeto), preservarlo tal cual en Explanation en vez de
                        // descartarlo — es exactamente el dato limpio que el llamador pidió.
                        try
                        {
                            JToken.Parse(jsonBlock);
                            Log.Info("[HTTPCLIENT:ParseResponse] jsonBlock es JSON válido pero no es un objeto LlmResponse (ej. array) — se devuelve tal cual en Explanation.");
                            return new LlmResponse
                            {
                                Explanation = jsonBlock,
                                Actions     = actions,
                                TokensIn    = tokensIn,
                                TokensOut   = tokensOut,
                                CostUsd     = costUsd
                            };
                        }
                        catch { /* jsonBlock tampoco es JSON válido standalone — sigue el fallback de abajo */ }
                    }
                }
            }
            // Detectar formato XML de tool call (nativos que opencode no tradujo)
            var xmlActions = ExtractXmlToolCalls(accumulated);
            if (xmlActions.Count > 0)
            {
                Log.Warn("[HTTPCLIENT:ParseResponse] Formato XML de tool call detectado. " + xmlActions.Count + " acción(es) extraídas.");
                foreach (var a in xmlActions)
                    a.Tool = ToolNameNormalizer.Normalize(a.Tool);
                return new LlmResponse
                {
                    Explanation = "Ejecutando con GxTools...",
                    Actions     = xmlActions,
                    TokensIn    = tokensIn,
                    TokensOut   = tokensOut,
                    CostUsd     = costUsd
                };
            }

            // Último intento: si el texto ES un envelope JSON (cualquier casing: explanation/Explanation),
            // extraer la explicación para NO mostrar ni guardar el JSON crudo en el chat.
            if (TrySalvageEnvelope(SanitizeJsonStringValues(CollapseStringConcatenation(accumulated)), tokensIn, tokensOut, costUsd, out var lastSalv))
            {
                lastSalv.Truncated = NotStopped() && !lastSalv.HasActions;
                return lastSalv;
            }

            Log.Warn("[HTTPCLIENT:ParseResponse] Texto no contiene JSON estructurado. Retornando como Explanation plana.");

            return new LlmResponse
            {
                Explanation = accumulated.Length > 0 ? accumulated : "Sin respuesta del LLM.",
                Actions     = actions,
                Truncated   = NotStopped() && actions.Count == 0,
                TokensIn    = tokensIn,
                TokensOut   = tokensOut,
                CostUsd     = costUsd
            };
        }

        private static LlmResponse Empty(string reason)
        {
            Log.Warn($"[HttpClient] {reason}");
            return new LlmResponse { Explanation = reason, Actions = new List<ToolCallEntry>() };
        }

        // Extrae explanation/actions de un envelope JSON tolerando el casing de las claves
        // (explanation/Explanation, actions/Actions, tool/Tool, parameters/Parameters). Evita que el
        // Chat muestre/guarde el JSON crudo cuando el LLM no respeta el formato exacto.
        private static bool TrySalvageEnvelope(string jsonText, int tokensIn, int tokensOut, decimal costUsd, out LlmResponse result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(jsonText)) return false;
            JObject jo;
            try { jo = JObject.Parse(jsonText); }
            catch
            {
                var sanitized = SanitizeJsonStringValues(jsonText);
                if (sanitized != jsonText)
                {
                    try { jo = JObject.Parse(sanitized); }
                    catch { return false; }
                }
                else return false;
            }

            var expl = GetPropCI(jo, "explanation");
            if (string.IsNullOrWhiteSpace(expl)) return false;

            var actions = new List<ToolCallEntry>();
            var actTok  = GetTokenCI(jo, "actions");
            if (actTok is JArray arr)
            {
                foreach (var it in arr)
                {
                    if (!(it is JObject ao)) continue;
                    var tool = GetPropCI(ao, "tool");
                    if (string.IsNullOrWhiteSpace(tool)) continue;
                    var pars = GetTokenCI(ao, "parameters") as JObject;
                    actions.Add(new ToolCallEntry
                    {
                        Tool       = ToolNameNormalizer.Normalize(tool),
                        Parameters = pars?.ToObject<Dictionary<string, object>>() ?? new Dictionary<string, object>()
                    });
                }
            }

            result = new LlmResponse
            {
                Explanation = FilterSystemReminder(expl),
                Actions     = actions,
                TokensIn    = tokensIn,
                TokensOut   = tokensOut,
                CostUsd     = costUsd
            };
            Log.Info("[HTTPCLIENT:ParseResponse] Envelope salvado (casing tolerante). Actions=" + actions.Count);
            return true;
        }

        private static JToken GetTokenCI(JObject jo, string name)
        {
            foreach (var p in jo.Properties())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    return p.Value;
            return null;
        }

        private static string GetPropCI(JObject jo, string name)
        {
            var t = GetTokenCI(jo, name);
            return (t != null && t.Type != JTokenType.Null) ? t.ToString() : null;
        }

        // Extrae ToolCallEntry desde texto libre (cuando el LLM pone las actions en Explanation).
        private static List<ToolCallEntry> ExtractActionsFromText(string text)
        {
            var result = new List<ToolCallEntry>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            var pos = 0;
            while (true)
            {
                var codeStart = text.IndexOf("```json", pos, StringComparison.OrdinalIgnoreCase);
                if (codeStart < 0) break;

                var lineStart = text.IndexOf('\n', codeStart);
                if (lineStart < 0) break;
                lineStart++;

                var codeEnd = text.IndexOf("```", lineStart, StringComparison.Ordinal);
                if (codeEnd <= lineStart) { pos = codeStart + 7; continue; }

                var block = text.Substring(lineStart, codeEnd - lineStart).Trim();
                pos = codeEnd + 3;

                TryParseToolCallBlock(block, result);
            }

            if (result.Count == 0)
            {
                var directStart = text.IndexOf("{", StringComparison.Ordinal);
                if (directStart >= 0)
                    TryParseToolCallBlock(text.Substring(directStart), result);
            }

            return result;
        }

        private static void TryParseToolCallBlock(string block, List<ToolCallEntry> result)
        {
            if (string.IsNullOrWhiteSpace(block)) return;
            try
            {
                if (block.TrimStart().StartsWith("["))
                {
                    var arr = JsonConvert.DeserializeObject<List<ToolCallEntry>>(block);
                    if (arr != null) result.AddRange(arr);
                }
                else
                {
                    var single = JsonConvert.DeserializeObject<ToolCallEntry>(block);
                    if (single?.Tool != null) result.Add(single);
                }
            }
            catch { /* bloque no es un ToolCallEntry válido */ }
        }

        private static string ExtractJsonBlock(string text, out string restAfterJson)
        {
            restAfterJson = string.Empty;
            var trimmed = text.Trim();

            var codeStart = trimmed.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (codeStart >= 0)
            {
                var start = trimmed.IndexOf('\n', codeStart) + 1;
                var searchFrom = start;
                var end = -1;
                while (searchFrom < trimmed.Length)
                {
                    var candidate = trimmed.IndexOf("```", searchFrom, StringComparison.Ordinal);
                    if (candidate < 0) break;
                    if (candidate > 0 && (trimmed[candidate - 1] == '\n' || trimmed[candidate - 1] == '\r'))
                    {
                        end = candidate;
                        break;
                    }
                    searchFrom = candidate + 3;
                }
                if (end > start)
                {
                    var jsonPart = trimmed.Substring(start, end - start).Trim();
                    if (end + 3 < trimmed.Length)
                        restAfterJson = trimmed.Substring(end + 3);
                    return jsonPart;
                }
            }

            if (trimmed.StartsWith("{"))
            {
                var end = FindJsonContainerEnd(trimmed, 0);
                if (end > 0 && end < trimmed.Length - 1)
                {
                    restAfterJson = trimmed.Substring(end + 1);
                    return trimmed.Substring(0, end + 1);
                }
                restAfterJson = string.Empty;
                return trimmed;
            }

            return null;
        }

        private static int FindJsonContainerEnd(string text, int start)
        {
            if (start >= text.Length) return -1;
            var stack = new Stack<char>();
            bool inString = false;
            bool escaped = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\' && inString) { escaped = true; continue; }
                if (c == '"') { inString = !inString; continue; }
                if (inString) continue;
                if (c == '{' || c == '[') { stack.Push(c == '{' ? '}' : ']'); }
                else if (c == '}' || c == ']')
                {
                    if (stack.Count == 0) return i;
                    var expected = stack.Pop();
                    if (c != expected) return i;
                    if (stack.Count == 0) return i;
                }
            }
            return -1;
        }

        // Modelos débiles a veces alucinan sintaxis JS dentro del JSON: "a" + "b" + "c" en vez de
        // un solo string literal. Colapsa esas cadenas de concatenación uniendo el contenido y
        // descartando comillas/operador + intermedios, para que el JSON quede válido.
        private static string CollapseStringConcatenation(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length);
            int i = 0;
            while (i < json.Length)
            {
                if (json[i] != '"')
                {
                    sb.Append(json[i]);
                    i++;
                    continue;
                }

                int start = i;
                i = SkipStringLiteral(json, i);
                string content = json.Substring(start + 1, i - start - 2);
                var merged = new StringBuilder(content);

                int j = i;
                while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
                while (j < json.Length && json[j] == '+')
                {
                    int afterPlus = j + 1;
                    while (afterPlus < json.Length && char.IsWhiteSpace(json[afterPlus])) afterPlus++;
                    if (afterPlus >= json.Length || json[afterPlus] != '"') break;

                    int nextStart = afterPlus;
                    int nextEnd = SkipStringLiteral(json, nextStart);
                    merged.Append(json.Substring(nextStart + 1, nextEnd - nextStart - 2));

                    i = nextEnd;
                    j = i;
                    while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
                }

                sb.Append('"').Append(merged).Append('"');
            }
            return sb.ToString();
        }

        // Devuelve el índice justo después del string literal (incluye comillas), respetando \" internos.
        private static int SkipStringLiteral(string json, int startQuoteIndex)
        {
            int i = startQuoteIndex + 1;
            while (i < json.Length)
            {
                if (json[i] == '\\' && i + 1 < json.Length) { i += 2; continue; }
                if (json[i] == '"') { i++; break; }
                i++;
            }
            return i;
        }

        private static string SanitizeJsonStringValues(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length);
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];

                if (escaped)
                {
                    sb.Append(c);
                    escaped = false;
                    continue;
                }

                if (c == '\\' && inString)
                {
                    sb.Append(c);
                    escaped = true;
                    continue;
                }

                if (c == '"')
                {
                    inString = !inString;
                    sb.Append(c);
                    continue;
                }

                if (inString && (c == '\n' || c == '\r'))
                {
                    sb.Append(c == '\n' ? "\\n" : "\\r");
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static List<ToolCallEntry> ExtractXmlToolCalls(string text)
        {
            var result = new List<ToolCallEntry>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            var invokeRegex = new System.Text.RegularExpressions.Regex(@"<invoke\s+name=""([^""]+)"">(.*?)</invoke>",
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var paramRegex = new System.Text.RegularExpressions.Regex(@"<parameter\s+name=""([^""]+)"">([^<]*)</parameter>",
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            foreach (System.Text.RegularExpressions.Match invokeMatch in invokeRegex.Matches(text))
            {
                var toolName   = invokeMatch.Groups[1].Value.Trim();
                var paramsText = invokeMatch.Groups[2].Value;

                var entry = new ToolCallEntry { Tool = toolName, Parameters = new Dictionary<string, object>() };
                foreach (System.Text.RegularExpressions.Match paramMatch in paramRegex.Matches(paramsText))
                {
                    var key = paramMatch.Groups[1].Value.Trim();
                    var val = FilterSystemReminder(paramMatch.Groups[2].Value.Trim());
                    entry.Parameters[key] = val;
                }

                result.Add(entry);
            }
            return result;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static (string providerID, string modelID) SplitModel(string model)
        {
            if (string.IsNullOrWhiteSpace(model))
                return ("", "");

            var slash = model.IndexOf('/');
            if (slash > 0)
                return (model.Substring(0, slash), model.Substring(slash + 1));

            return ("anthropic", model);
        }

        private static string ReadContextFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                var content = File.ReadAllText(path, Encoding.UTF8);
                Log.Info($"[HttpClient] Contexto cargado: {content.Length} chars desde '{path}'.");
                return content;
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo leer contexto '{path}': {ex.Message}");
                return null;
            }
        }

        private static int ReadIntAny(JToken node, params string[] keys)
        {
            foreach (var key in keys)
            {
                var val = node[key];
                if (val != null)
                {
                    var i = val.Value<int?>() ?? 0;
                    if (i > 0) return i;
                }
            }
            return 0;
        }

        private static decimal ReadDecimalAny(JToken node, params string[] keys)
        {
            foreach (var key in keys)
            {
                var val = node[key];
                if (val != null)
                {
                    var d = val.Value<decimal?>() ?? 0m;
                    if (d > 0m) return d;
                }
            }
            return 0m;
        }

        private static string FilterSystemReminder(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return text.Replace("<system-reminder>", "").Replace("</system-reminder>", "");
        }
    }
}
