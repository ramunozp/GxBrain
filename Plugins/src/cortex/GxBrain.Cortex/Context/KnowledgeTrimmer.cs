using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Recorta un documento markdown a un tope de caracteres conservando las secciones '##' más
    /// relevantes para el prompt (las que comparten más palabras con él), en su orden original, y
    /// agrega un aviso de recorte. Lógica pura, sin estado.
    /// </summary>
    public static class KnowledgeTrimmer
    {
        private const string NoticeFormat = "\n\n> [GxBrain: contenido recortado por tamaño — {0} de {1} secciones incluidas]";
        private const int NoticeReserve = 110;

        public static string TrimToBudget(string text, int maxChars, string lowerPrompt)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.Length <= maxChars) return text;
            if (maxChars <= NoticeReserve) return null;

            var budget = maxChars - NoticeReserve;
            var parts = SplitSections(text);           // parts[0] = preámbulo (antes del primer '## ')
            var words = PromptWords(lowerPrompt);

            var chosen = new SortedSet<int>();
            int used = 0;

            // Preámbulo: siempre primero; si no cabe entero se corta por línea.
            if (parts.Count > 0 && parts[0].Length > 0)
            {
                var pre = parts[0].Length <= budget ? parts[0] : CutAtLine(parts[0], budget);
                parts[0] = pre;
                used += pre.Length;
                chosen.Add(0);
            }

            var order = Enumerable.Range(1, Math.Max(0, parts.Count - 1))
                .OrderByDescending(i => Score(parts[i], words))
                .ThenBy(i => i);
            foreach (var i in order)
            {
                if (used + parts[i].Length > budget) continue;   // prueba con las siguientes, más chicas
                chosen.Add(i);
                used += parts[i].Length;
            }

            var sb = new StringBuilder();
            foreach (var i in chosen) sb.Append(parts[i]);
            var result = sb.ToString().TrimEnd();
            if (result.Length == 0) result = CutAtLine(text, budget);
            var included = chosen.Count(i => i > 0);
            return result + string.Format(NoticeFormat, included, Math.Max(0, parts.Count - 1));
        }

        private static List<string> SplitSections(string text)
        {
            var parts = new List<string>();
            var cur = new StringBuilder();
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.StartsWith("## ") && cur.Length > 0 || (line.StartsWith("## ") && parts.Count == 0))
                {
                    parts.Add(cur.ToString());
                    cur.Clear();
                }
                cur.Append(line).Append('\n');
            }
            parts.Add(cur.ToString());
            return parts;
        }

        private static string CutAtLine(string s, int max)
        {
            if (s.Length <= max) return s;
            var cut = s.LastIndexOf('\n', Math.Max(0, max - 1));
            return cut > max / 2 ? s.Substring(0, cut) : s.Substring(0, max);
        }

        private static HashSet<string> PromptWords(string lowerPrompt)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrWhiteSpace(lowerPrompt)) return set;
            var sb = new StringBuilder();
            foreach (var c in lowerPrompt + " ")
            {
                if (char.IsLetterOrDigit(c) || c == '_') { sb.Append(c); continue; }
                if (sb.Length >= 4) set.Add(sb.ToString());
                sb.Clear();
            }
            return set;
        }

        private static int Score(string section, HashSet<string> words)
        {
            if (words.Count == 0) return 0;
            var lower = section.ToLowerInvariant();
            return words.Count(w => lower.Contains(w));
        }
    }
}
