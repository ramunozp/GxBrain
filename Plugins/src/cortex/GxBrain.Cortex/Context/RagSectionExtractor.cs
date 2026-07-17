using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Extrae secciones (headers <c>##</c>) de un archivo RAG/skill, y lista el catálogo de secciones.
    /// Lógica pura — usada para el contexto upfront por tipo y para el loop needs_knowledge.
    /// </summary>
    public static class RagSectionExtractor
    {
        /// <summary>Lista los títulos de las secciones <c>##</c> (catálogo de conceptos).</summary>
        public static IReadOnlyList<string> ListSections(string ragText)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(ragText)) return list;
            foreach (Match m in Regex.Matches(ragText, @"^##\s+(.+?)\s*$", RegexOptions.Multiline))
                list.Add(m.Groups[1].Value);
            return list;
        }

        /// <summary>Devuelve el contenido de una sección <c>## título</c> (hasta el próximo <c>##</c>), o null.</summary>
        public static string Extract(string ragText, string sectionTitle)
        {
            if (string.IsNullOrEmpty(ragText) || string.IsNullOrWhiteSpace(sectionTitle)) return null;

            var lines = ragText.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder();
            bool inSection = false;

            foreach (var line in lines)
            {
                if (Regex.IsMatch(line, @"^##\s+"))
                {
                    var title = Regex.Replace(line, @"^##\s+", "").Trim();
                    if (inSection) break; // llegó el próximo ## → fin de la sección
                    if (string.Equals(title, sectionTitle.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        inSection = true;
                        sb.AppendLine(line);
                        continue;
                    }
                }
                if (inSection) sb.AppendLine(line);
            }
            return inSection ? sb.ToString().TrimEnd() : null;
        }
    }
}
