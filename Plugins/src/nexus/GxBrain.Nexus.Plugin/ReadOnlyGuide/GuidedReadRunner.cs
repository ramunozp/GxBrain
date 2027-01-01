using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.ReadOnlyGuide
{
    /// <summary>
    /// Ejecuta las comprobaciones de la guía con tools de lectura y devuelve las que faltan. Sin estado: la lectura
    /// llega como delegado (en producción, el envoltorio de tools). Si una lectura falla, la comprobación cuenta como faltante.
    /// </summary>
    public static class GuidedReadRunner
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GuidedReadRunner));

        /// <summary>Lectura de una tool: nombre + argumentos → resultado.</summary>
        public delegate ToolResult ReadTool(string tool, Dictionary<string, object> args);

        /// <summary>Comprobaciones que no se cumplen, con su texto para el usuario.</summary>
        public static List<string> MissingTexts(IEnumerable<GuidedCheck> checks, ReadTool read)
            => MissingDetailed(checks, read).Select(kv => kv.Value).ToList();

        /// <summary>Igual que MissingTexts, pero con la comprobación que falla junto a su texto (para agrupar por objeto).</summary>
        public static List<KeyValuePair<GuidedCheck, string>> MissingDetailed(IEnumerable<GuidedCheck> checks, ReadTool read)
        {
            var missing = new List<KeyValuePair<GuidedCheck, string>>();
            if (checks == null) return missing;
            foreach (var c in checks)
            {
                var text = Evaluate(c, read);
                if (text != null) missing.Add(new KeyValuePair<GuidedCheck, string>(c, text));
            }
            return missing;
        }

        private static string Evaluate(GuidedCheck c, ReadTool read)
        {
            // Sin lectura posible: pendiente con su texto («confírmalo tú»); nunca se da por hecha.
            if (c.Kind == "unverifiable") return Describe(c);
            var request = GuidedReadRules.RequestFor(c);
            if (request == null)
                return Describe(c) + " (no se puede leer desde la KB)";

            ToolResult result;
            try
            {
                result = read(request.Tool, request.Args);
            }
            catch (Exception ex)
            {
                Log.Warn($"[ReadOnly] lectura '{request.Tool}' falló para '{c.ObjectName}': {ex.Message}");
                return Describe(c);
            }
            if (result == null || !result.Success)
                return Describe(c);

            var data = result.Data == null ? null : JToken.FromObject(result.Data);
            return GuidedReadRules.Missing(c, data) == null ? null : Describe(c);
        }

        private static string Describe(GuidedCheck c) => string.IsNullOrWhiteSpace(c.UserText) ? c.Kind : c.UserText;
    }
}
