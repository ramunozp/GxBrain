using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>Aparición de un nombre dentro de la instancia de un patrón.</summary>
    public class PatternUsageMatch
    {
        /// <summary>XPath del elemento; sirve como 'path' de get_pattern_instance.</summary>
        public string path { get; set; }
        public string elementType { get; set; }
        /// <summary>Atributo del XML donde aparece; "(texto)" si está en el contenido del elemento.</summary>
        public string field { get; set; }
        public string value { get; set; }
    }

    /// <summary>
    /// Busca un identificador (atributo, variable, procedimiento, acción...) en el XML de una instancia de patrón.
    /// Compara palabras completas en cualquier valor, sin codificar nombres del esquema: así también encuentra usos
    /// dentro de condiciones y referencias con prefijo GUID. Sin SDK: se prueba sin el IDE.
    /// </summary>
    public static class PatternUsageFinder
    {
        private const int MaxValueChars = 200;

        /// <summary>Lanza <see cref="XmlException"/> si el XML no es válido.</summary>
        public static List<PatternUsageMatch> Find(string xml, string name, int maxMatches)
        {
            var result = new List<PatternUsageMatch>();
            if (string.IsNullOrWhiteSpace(xml) || string.IsNullOrWhiteSpace(name) || maxMatches < 1) return result;

            // Límites propios y no \b: el nombre puede empezar con '&'.
            var word = new Regex(@"(?<!\w)" + Regex.Escape(name.Trim()) + @"(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            foreach (var el in PatternXmlTree.LoadXml(xml).SelectNodes("//*").Cast<XmlElement>())
            {
                foreach (XmlAttribute a in el.Attributes)
                {
                    if (a.Name.StartsWith("xmlns", StringComparison.Ordinal) || !word.IsMatch(a.Value)) continue;
                    result.Add(Match(el, a.LocalName, a.Value));
                    if (result.Count >= maxMatches) return result;
                }
                foreach (XmlNode c in el.ChildNodes)
                {
                    if (!(c is XmlText || c is XmlCDataSection) || !word.IsMatch(c.Value)) continue;
                    result.Add(Match(el, "(texto)", c.Value.Trim()));
                    if (result.Count >= maxMatches) return result;
                }
            }
            return result;
        }

        private static PatternUsageMatch Match(XmlElement el, string field, string value) => new PatternUsageMatch
        {
            path = PathOf(el),
            elementType = el.LocalName,
            field = field,
            value = value.Length <= MaxValueChars ? value : value.Substring(0, MaxValueChars) + "..."
        };

        // Posición solo entre hermanos del mismo nombre, para que el path siempre apunte a un único elemento.
        private static string PathOf(XmlElement el)
        {
            var parts = new Stack<string>();
            for (var cur = el; cur != null; cur = cur.ParentNode as XmlElement)
            {
                var siblings = cur.ParentNode.ChildNodes.OfType<XmlElement>().Where(s => s.Name == cur.Name).ToList();
                parts.Push(siblings.Count == 1 ? cur.Name : $"{cur.Name}[{siblings.IndexOf(cur) + 1}]");
            }
            return "/" + string.Join("/", parts);
        }
    }
}
