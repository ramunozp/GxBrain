using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Xml;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>Nodo del árbol normalizado de una instancia de patrón.</summary>
    public class PatternNode
    {
        public string type { get; set; }
        public string name { get; set; }
        public Dictionary<string, string> attributes { get; set; }
        public string text { get; set; }
        public List<PatternNode> children { get; set; }
        /// <summary>Cantidad de hijos no incluidos por maxDepth/maxNodes (0 = ninguno).</summary>
        public int childrenOmitted { get; set; }
    }

    /// <summary>Resultado de normalizar el XML de una instancia.</summary>
    public class PatternTreeResult
    {
        public string Path { get; set; }
        public int MatchCount { get; set; }
        public PatternNode Root { get; set; }
        public int NodeCount { get; set; }
        public bool Truncated { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Normaliza el XML de una instancia de patrón (PatternInstancePart.ToXmlDocument) a un árbol DTO
    /// con límites de profundidad y de nodos. No usa tipos del SDK: se prueba sin el IDE.
    /// Los nombres de elemento y atributo son datos del esquema del patrón: no se codifican aquí.
    /// </summary>
    public static class PatternXmlTree
    {
        private static readonly Regex DefaultNamespace =
            new Regex("\\sxmlns=\"[^\"]*\"", RegexOptions.Compiled);

        /// <summary>
        /// path: vacío = raíz; o ruta/XPath desde la raíz (ej. "instance/level/selection" o "level/selection").
        /// </summary>
        public static PatternTreeResult Build(string xml, string path, int maxDepth, int maxNodes)
        {
            var result = new PatternTreeResult { Path = path ?? string.Empty };
            if (string.IsNullOrWhiteSpace(xml))
            {
                result.Error = "El XML de la instancia está vacío.";
                return result;
            }
            if (maxDepth < 1) maxDepth = 1;
            if (maxNodes < 1) maxNodes = 1;

            var start = Select(xml, path, result);
            if (start == null) return result;
            int count = 0;
            bool truncated = false;
            result.Root = Convert(start, 1, maxDepth, maxNodes, ref count, ref truncated);
            result.NodeCount = count;
            result.Truncated = truncated;
            return result;
        }

        /// <summary>XML (OuterXml) del primer elemento que cumple el path; null con 'error' si no existe.</summary>
        public static string SubtreeXml(string xml, string path, out string error)
        {
            var r = new PatternTreeResult { Path = path ?? string.Empty };
            var el = Select(xml, path, r);
            error = r.Error;
            return el?.OuterXml;
        }

        /// <summary>Carga el XML sin su namespace por defecto, que rompe los XPath simples. Lanza XmlException si es inválido.</summary>
        internal static XmlDocument LoadXml(string xml)
        {
            var doc = new XmlDocument();
            doc.LoadXml(DefaultNamespace.Replace(xml, string.Empty));
            return doc;
        }

        // Carga el XML y resuelve el path. Deja Error/MatchCount en 'result'. Null si falla.
        private static XmlElement Select(string xml, string path, PatternTreeResult result)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                result.Error = "El XML de la instancia está vacío.";
                return null;
            }

            XmlDocument doc;
            try
            {
                doc = LoadXml(xml);
            }
            catch (XmlException ex)
            {
                result.Error = "XML de instancia inválido: " + ex.Message;
                return null;
            }

            XmlNode start = doc.DocumentElement;
            if (string.IsNullOrWhiteSpace(path))
            {
                result.MatchCount = 1;
            }
            else
            {
                try
                {
                    var p = path.Trim();
                    var rootName = doc.DocumentElement.Name;
                    XmlNodeList list;
                    if (p.StartsWith("/", StringComparison.Ordinal))
                        list = doc.SelectNodes(p);
                    else if (p.Equals(rootName, StringComparison.Ordinal)
                          || p.StartsWith(rootName + "/", StringComparison.Ordinal)
                          || p.StartsWith(rootName + "[", StringComparison.Ordinal))
                        list = doc.SelectNodes("/" + p);
                    else
                        list = doc.DocumentElement.SelectNodes(p);

                    result.MatchCount = list?.Count ?? 0;
                    if (result.MatchCount == 0)
                    {
                        result.Error = $"El path '{path}' no existe en la instancia.";
                        return null;
                    }
                    start = list[0];
                }
                catch (System.Xml.XPath.XPathException ex)
                {
                    result.Error = $"Path/XPath inválido '{path}': {ex.Message}";
                    return null;
                }
            }

            if (!(start is XmlElement el))
            {
                result.Error = $"El path '{path}' no apunta a un elemento.";
                return null;
            }
            return el;
        }
        private static PatternNode Convert(XmlElement el, int depth, int maxDepth, int maxNodes,
            ref int count, ref bool truncated)
        {
            count++;
            var node = new PatternNode { type = el.LocalName };

            foreach (XmlAttribute a in el.Attributes)
            {
                if (a.Name.StartsWith("xmlns", StringComparison.Ordinal)) continue;
                if (a.LocalName == "name") { node.name = a.Value; continue; }
                if (node.attributes == null) node.attributes = new Dictionary<string, string>();
                node.attributes[a.LocalName] = a.Value;
            }

            var childElements = new List<XmlElement>();
            string text = null;
            foreach (XmlNode c in el.ChildNodes)
            {
                if (c is XmlElement ce) childElements.Add(ce);
                else if ((c is XmlText || c is XmlCDataSection) && !string.IsNullOrWhiteSpace(c.Value))
                    text = (text ?? string.Empty) + c.Value.Trim();
            }
            if (text != null) node.text = text;

            if (childElements.Count == 0) return node;

            if (depth >= maxDepth)
            {
                node.childrenOmitted = childElements.Count;
                truncated = true;
                return node;
            }

            node.children = new List<PatternNode>();
            for (int i = 0; i < childElements.Count; i++)
            {
                if (count >= maxNodes)
                {
                    node.childrenOmitted = childElements.Count - i;
                    truncated = true;
                    break;
                }
                node.children.Add(Convert(childElements[i], depth + 1, maxDepth, maxNodes, ref count, ref truncated));
            }
            return node;
        }

        /// <summary>Recorta un texto a maxChars; devuelve si se recortó.</summary>
        public static string Clip(string text, int maxChars, out bool clipped)
        {
            clipped = false;
            if (text == null) return null;
            if (maxChars < 1 || text.Length <= maxChars) return text;
            clipped = true;
            return text.Substring(0, maxChars);
        }
    }
}
