using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Compara texto escrito (código, CSS, XML de formularios) con el releído, tolerando los ajustes de
    /// formato del SDK y el contenido que GeneXus o un pattern agregan alrededor.
    /// </summary>
    public static class ReadBackText
    {
        private static readonly Regex ControlName =
            new Regex(@"\bcontrolName\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);

        // Identificador, bloque de espacios o un carácter suelto.
        private static readonly Regex Token = new Regex(@"[A-Za-z_]\w*|\s+|[\s\S]", RegexOptions.CultureInvariant);

        /// <summary>
        /// null si lo escrito está dentro de lo guardado (sin mirar espacios ni mayúsculas). GeneXus puede anteponer
        /// un calificador de módulo (<c>Modulo.</c> o <c>Modulo.Sub.</c>) a un nombre de objeto que lo escrito tenía
        /// sin calificar; ese caso se acepta. Cualquier otro cambio sigue siendo diferencia.
        /// </summary>
        public static string Missing(string label, string written, string saved)
        {
            var expected = Compact(written);
            var actual = Compact(saved);
            if (expected.Length == 0) return null;
            if (actual.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0) return null;
            if (ContainsWithModuleQualifiers(written, saved)) return null;
            return $"{label}: el texto escrito ({written.Length} caracteres) no está en lo guardado " +
                   $"({saved?.Length ?? 0} caracteres)";
        }

        // Busca lo escrito en lo guardado permitiendo calificadores de módulo agregados delante de identificadores que
        // lo escrito tiene sin calificar. No se acepta calificador tras '&' (variable) ni tras '.' (ya calificado), ni
        // dentro de un literal entre comillas simples. Los espacios no cuentan, igual que en Compact.
        private static bool ContainsWithModuleQualifiers(string written, string saved)
        {
            if (string.IsNullOrEmpty(written) || string.IsNullOrEmpty(saved)) return false;
            var regex = new Regex(BuildQualifiedPattern(written), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (Match match in regex.Matches(saved))
            {
                if (QualifiersOutsideLiterals(saved, match)) return true;
            }
            return false;
        }

        private static string BuildQualifiedPattern(string written)
        {
            var sb = new System.Text.StringBuilder();
            foreach (Match t in Token.Matches(written))
            {
                var s = t.Value;
                if (char.IsWhiteSpace(s[0])) continue; // los espacios se toleran entre cualquier par de elementos
                if (sb.Length > 0) sb.Append(@"\s*");
                if (!(char.IsLetter(s[0]) || s[0] == '_'))
                {
                    sb.Append(Regex.Escape(s));
                    continue;
                }
                char prev = t.Index > 0 ? written[t.Index - 1] : '\0';
                if (prev == '.' || prev == '&')
                    sb.Append(Regex.Escape(s)).Append(@"(?!\w)");
                else
                    sb.Append(@"(?<![\w&.])(?:(?<q>[A-Za-z_]\w*)\.)*").Append(Regex.Escape(s)).Append(@"(?!\w)");
            }
            return sb.ToString();
        }

        // True si cada calificador agregado del match cae fuera de literales (cantidad par de comillas antes).
        private static bool QualifiersOutsideLiterals(string actual, Match match)
        {
            foreach (Capture q in match.Groups["q"].Captures)
            {
                int quotesBefore = 0;
                for (int i = 0; i < q.Index; i++)
                    if (actual[i] == '\'') quotesBefore++;
                if (quotesBefore % 2 != 0) return false;
            }
            return true;
        }

        /// <summary>null si cada control con nombre del formulario escrito existe en el guardado.</summary>
        public static string MissingControls(string written, string saved)
        {
            if (string.IsNullOrWhiteSpace(written)) return null;
            if (string.IsNullOrWhiteSpace(saved)) return "el formulario quedó vacío";
            var present = new HashSet<string>(Controls(saved), StringComparer.OrdinalIgnoreCase);
            var missing = Controls(written).Where(c => !present.Contains(c)).Distinct().ToList();
            return missing.Count == 0 ? null
                : $"faltan {missing.Count} control(es) en el formulario: {string.Join(", ", missing.Take(10))}";
        }

        private static IEnumerable<string> Controls(string xml)
            => ControlName.Matches(xml).Cast<Match>().Select(m => m.Groups[1].Value);

        private static string Compact(string text)
            => text == null ? string.Empty : new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
    }
}
