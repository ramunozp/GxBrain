using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Causa raíz de un bug real (2026-07-16, KB TravelAgency_GX16Course): en KBs grandes, la
    /// redacción se divide en sub-fases (ver instrucción (13) de GenerateKbDocumentationTool) y,
    /// cuando una sección no entraba en una sola sub-fase, el LLM volvía a escribir el mismo
    /// heading numerado para la parte siguiente — "## 8. Reglas de negocio" / "### 8.1" /
    /// "## 9. Glosario" terminaron repetidos hasta 6 veces en el mismo reporte, con la numeración
    /// saltando de un lado a otro sin ningún sentido.
    ///
    /// Reforzar la instrucción no alcanza por sí solo (mismo aprendizaje que D2ClassesNormalizer:
    /// un LLM puede ignorar una instrucción de texto bajo presión de tiempo/tamaño). Esta clase es
    /// la salvaguarda determinística: recorre el markdown final y, para cada heading NUMERADO
    /// ("## N. Título" o "### N.M Título") que ya apareció antes con el mismo número, lo convierte
    /// en un separador liviano en negrita en vez de dejarlo como heading duplicado — el contenido
    /// de esa sub-fase se conserva íntegro, solo se saca el encabezado repetido.
    /// </summary>
    internal static class HeadingDeduplicator
    {
        private static readonly Regex HeadingRx =
            new Regex(@"^(?<hashes>#{2,3})\s+(?<num>\d+(?:\.\d+)?)\.?\s+(?<title>.+)$", RegexOptions.Multiline);

        public static string Deduplicate(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;

            var seen = new HashSet<string>();
            return HeadingRx.Replace(markdown, m =>
            {
                var num = m.Groups["num"].Value;
                var title = m.Groups["title"].Value.Trim();
                if (seen.Add(num)) return m.Value;   // primera vez que aparece este número: se deja tal cual

                // Ya se usó este número antes en el reporte — no puede volver a ser un heading
                // numerado (rompería el índice y confundiría al lector). Se deja como continuación
                // liviana, conservando el título como pista de qué sigue.
                return "**" + title + " (continuación)**";
            });
        }

        /// <summary>
        /// Lista, en orden y sin duplicados, los headings numerados YA escritos en el markdown
        /// acumulado hasta ahora — pensado para devolvérselo al LLM en la respuesta de
        /// save_kb_documentation (mode=append, isFinal=false), como dato de HECHO (leído del
        /// archivo real, no algo que el LLM tenga que recordar de la conversación) para que sepa
        /// qué números ya usó y no los repita en la sub-fase siguiente — el mecanismo raíz que
        /// reemplaza confiar en que el LLM "se acuerde" (causa real del bug de 2026-07-16).
        /// </summary>
        public static List<string> ListHeadings(string markdown)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(markdown)) return result;

            var seen = new HashSet<string>();
            foreach (Match m in HeadingRx.Matches(markdown))
            {
                var num = m.Groups["num"].Value;
                if (!seen.Add(num)) continue;
                result.Add(num + ". " + m.Groups["title"].Value.Trim());
            }
            return result;
        }
    }
}
