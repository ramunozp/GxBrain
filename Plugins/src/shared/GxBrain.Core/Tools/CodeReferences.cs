using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Qué otros objetos y atributos menciona el código GeneXus que escribe una acción. Los comentarios y las
    /// cadenas no cuentan, y los nombres solo coinciden como token completo.
    /// </summary>
    public static class CodeReferences
    {
        private static readonly string[] CodeKeys = { "rule", "eventCode", "content", "condition" };

        // "new" como sentencia (no "&x = new()" ni "= new Tipo()") o "for each". La palabra previa solo
        // descarta en la misma línea: un "EndIf" o un "&x" en la línea anterior no anula el New que sigue.
        private static readonly Regex DataAccess = new Regex(
            @"(?<![=.]\s*)(?<![\w&][ \t]*)\bnew\b(?!\s*\()|\bfor\s+each\b", RegexOptions.IgnoreCase);

        // Identificadores que no son variables ni miembros.
        private static readonly Regex Identifier = new Regex(@"(?<![\w&.])[\p{L}_]\w*");

        /// <summary>true si la acción escribe código.</summary>
        public static bool WritesCode(ToolCallEntry action) => CodeOf(action).Length > 0;

        /// <summary>Código de la acción sin comentarios ni cadenas; vacío si no escribe código.</summary>
        public static string CodeOf(ToolCallEntry action)
        {
            if (action?.Parameters == null) return string.Empty;
            var tool = ToolNameNormalizer.Normalize(action.Tool);
            if (action.Parameters.TryGetValue("actions", out var v) && v is IEnumerable<ToolCallEntry> nested)
                return string.Join("\n", nested.Select(CodeOf));
            if (tool != "add_rule" && tool != "add_event" && tool != "set_part_content"
                && tool != "add_dataselector_condition") return string.Empty;
            if (action.Parameters.TryGetValue("partName", out var part)
                && string.Equals(part?.ToString(), "DocumentationPart", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return Clean(string.Join("\n", CodeKeys.Select(k =>
                action.Parameters.TryGetValue(k, out var c) ? c?.ToString() : null).Where(c => c != null)));
        }

        /// <summary>
        /// Objetos de 'names' que el código llama: "X.Call/Udp/Submit/Link", "X(" o "Call(X, ...)"; admite
        /// calificación por los módulos de 'qualifiers' ("Modulo.X").
        /// </summary>
        public static IEnumerable<string> Calls(string code, IEnumerable<string> names, IEnumerable<string> qualifiers = null)
        {
            if (string.IsNullOrEmpty(code)) yield break;
            var modules = string.Join("|", (qualifiers ?? Enumerable.Empty<string>()).Select(Regex.Escape));
            var prefix = modules.Length > 0 ? @"(?:(?:" + modules + @")\s*\.\s*)*" : "";
            foreach (var name in names)
            {
                var token = @"(?<![\w&.])" + prefix + Regex.Escape(name) + @"(?!\w)";
                if (Regex.IsMatch(code, token + @"\s*(?:\(|\.\s*(?:Call|Udp|Submit|Link)\b)", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(code, @"\b(?:Call|Udp|Submit|Link)\s*\(\s*" + prefix + Regex.Escape(name) + @"(?!\w)",
                        RegexOptions.IgnoreCase))
                    yield return name;
            }
        }

        /// <summary>
        /// Identificadores de un código que accede a datos (New o For Each): candidatos a atributos.
        /// Vacío si el código no accede a datos.
        /// </summary>
        public static IEnumerable<string> DataIdentifiers(string code)
            => string.IsNullOrEmpty(code) || !DataAccess.IsMatch(code)
                ? Enumerable.Empty<string>()
                : Identifier.Matches(code).Cast<Match>().Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase);

        // Quita comentarios (// y /* */) y vacía las cadenas '...' y "...".
        private static string Clean(string code)
        {
            var sb = new StringBuilder(code.Length);
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                char next = i + 1 < code.Length ? code[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i + 1 < code.Length && code[i + 1] != '\n') i++;
                }
                else if (c == '/' && next == '*')
                {
                    int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? code.Length : end + 1;
                    sb.Append(' ');
                }
                else if (c == '\'' || c == '"')
                {
                    while (i + 1 < code.Length && code[i + 1] != c && code[i + 1] != '\n') i++;
                    if (i + 1 < code.Length && code[i + 1] == c) i++;
                    sb.Append("''");
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
