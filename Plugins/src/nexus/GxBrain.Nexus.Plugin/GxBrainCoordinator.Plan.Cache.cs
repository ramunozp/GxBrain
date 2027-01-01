using System;
using GxBrain.Memory.SqlServer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    // Caché de resultados de prompt (texto + estado aplicado) — ver GxBrainCoordinator.Plan.cs
    // para el flujo de validate_plan/apply_plan que la usa.
    public partial class GxBrainCoordinator
    {
        // Escrituras en la KB vistas por este coordinator y foto de cada planId al terminar de validarlo.
        private readonly KbWriteCounter _kbWrites = new KbWriteCounter();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ValidatedPlanFreshness> _planFreshness
            = new System.Collections.Concurrent.ConcurrentDictionary<string, ValidatedPlanFreshness>();

        // Guarda el resultado limpio asociado al prompt (+ estado aplicado), para que repetir el mismo
        // mensaje salga del caché mostrando el texto y los badges correctos.
        private void CachePromptResult(string prompt, string cleanText, bool? applied)
        {
            if (_cache == null || string.IsNullOrEmpty(prompt)) return;
            var key = CacheRepository.ComputeHash((_session.KbPath ?? "") + "|" + (_session.EnvironmentPath ?? "") + "|" + (_chatSessionId ?? _session.SessionId ?? "") + "|" + (_model ?? "") + "|" + (prompt ?? ""));
            try { _cache.Set(key, PackCache(cleanText ?? "", applied)); }
            catch (Exception ex) { Log.Warn("[GxBrain] CachePromptResult: " + ex.Message); }
        }

        // El valor cacheado guarda el TEXTO limpio + el estado aplicado (interno, NUNCA se muestra crudo).
        // 'a': "n" = sin estado (informativa); "y" = aplicado; "x" = no aplicado.
        private static string PackCache(string cleanText, bool? applied)
        {
            var a = applied == null ? "n" : (applied.Value ? "y" : "x");
            return new JObject { ["_gxc"] = 1, ["t"] = cleanText ?? "", ["a"] = a }.ToString(Formatting.None);
        }

        // Lee un valor cacheado. Soporta el formato nuevo (_gxc), el panelJson viejo (explanation) y texto plano.
        private static (string Text, bool? Applied) UnpackCache(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return (stored, null);
            var t = stored.TrimStart();
            if (t.StartsWith("{"))
            {
                try
                {
                    var jo = JObject.Parse(t);
                    if (jo["_gxc"] != null)
                    {
                        var a = (string)jo["a"];
                        bool? applied = a == "y" ? true : (a == "x" ? (bool?)false : null);
                        return ((string)jo["t"] ?? "", applied);
                    }
                }
                catch { /* no era nuestro formato */ }
            }
            // Formato viejo (panelJson) o texto plano → limpiar y sin estado.
            return (SanitizeHistoryText(stored), null);
        }
    }
}
