using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Dependencia circular entre objetos del plan: X llama a P en su código y P usa X. Función pura: no lee la KB.
    /// La guía crea X sin ese código, crea P y pega el código de X al final. Usa CodeReferences (sin comentarios ni cadenas).
    /// </summary>
    public static class GuidedCycles
    {
        /// <summary>Una acción que se deja para el final, con el objeto que la contiene y el que llama.</summary>
        public sealed class Deferred
        {
            public ToolCallEntry Action { get; set; }
            public string Owner { get; set; }
            public string Callee { get; set; }
        }

        /// <summary>Acciones de código cuyo objeto llama a otro que, a su vez, usa el primero. Vacío si no hay ciclo.</summary>
        public static List<Deferred> Find(IList<ToolCallEntry> actions)
        {
            var result = new List<Deferred>();
            var list = (actions ?? new List<ToolCallEntry>()).Where(a => a != null).ToList();
            var objects = list.Select(ActionTarget.NameOf).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            foreach (var caller in list)
            {
                var owner = ActionTarget.NameOf(caller);
                if (string.IsNullOrWhiteSpace(owner) || !CodeReferences.WritesCode(caller)) continue;
                var code = CodeReferences.CodeOf(caller);
                var others = objects.Where(o => !string.Equals(o, owner, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var callee in CodeReferences.Calls(code, others))
                {
                    if (!UsesObject(list, callee, owner)) continue;
                    result.Add(new Deferred { Action = caller, Owner = owner, Callee = callee });
                    break;
                }
            }
            return result;
        }

        // ¿El código de 'callee' en el plan menciona a 'owner' como token completo?
        private static bool UsesObject(IList<ToolCallEntry> list, string callee, string owner)
        {
            var calleeCode = string.Join("\n", list
                .Where(a => string.Equals(ActionTarget.NameOf(a), callee, StringComparison.OrdinalIgnoreCase) && CodeReferences.WritesCode(a))
                .Select(CodeReferences.CodeOf));
            if (calleeCode.Length == 0) return false;
            return Regex.IsMatch(calleeCode, @"(?<![\w])" + Regex.Escape(owner) + @"(?![\w])", RegexOptions.IgnoreCase);
        }
    }
}
