using System.Collections.Generic;
using System.Linq;
using Artech.Common.Diagnostics;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// Traduce los mensajes de KBObject.Validate al mismo texto ("GeneXus rechazó ... DETALLE DE GENEXUS")
    /// que dan las tools de escritura cuando Save rechaza.
    /// </summary>
    public abstract class RejectionFormatter : KbToolBase
    {
        public static bool LooksLikeException(string detail)
            => detail != null && (detail.Contains("\n   at ") || detail.Contains("\n   en "));

        /// <summary>Igual, a partir de textos (para llamadores sin referencia al SDK).</summary>
        public static string FormatText(string name, string type, IList<ToolCallEntry> actions, params string[] errors)
        {
            var output = new OutputMessages();
            foreach (var error in errors) output.Add(new OutputError(error));
            return Format(name, type, actions, output);
        }

        public static string Format(string name, string type, IList<ToolCallEntry> actions, OutputMessages output)
        {
            // La validación es del objeto entero: se describe con la última acción de código.
            var last = actions.LastOrDefault(a => Attempted(a) != null);
            var target = $"'{type}:{name}'";
            string action;
            switch (ToolNameNormalizer.Normalize(last?.Tool))
            {
                case "set_part_content": action = $"guardar {target} ({Read(last, "partName")})"; break;
                case "add_rule": action = $"guardar rule en {target}"; break;
                case "add_event": action = $"guardar evento '{Read(last, "eventName")}' en {target}"; break;
                default: action = $"guardar {target}"; break;
            }
            return BuildSaveError(action, new ValidationException($"Validation of {type} '{name}' failed.", output),
                Attempted(last));
        }

        private static string Attempted(ToolCallEntry a)
            => Read(a, "content") ?? Read(a, "rule") ?? Read(a, "eventCode");

        private static string Read(ToolCallEntry a, string key)
            => a?.Parameters != null && a.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
    }
}
