using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Convierte el XML del WebForm (GxMultiForm) en un árbol de layout compacto y legible,
    /// pensado para que el LLM dibuje wireframes/mockups en la vista funcional sin recibir
    /// el XML completo (que es enorme y ruidoso). Solo estructura: contenedores, controles,
    /// captions y nombres.
    /// </summary>
    internal static class FormLayoutParser
    {
        private const int MaxOutputChars = 4000;

        // Atributos que aportan al wireframe; el resto del XML (estilos, GUIDs) se descarta.
        private static readonly string[] InterestingAttrs =
            { "ControlName", "controlName", "name", "Caption", "caption", "class", "ControlType" };

        /// <summary>Devuelve el árbol indentado, o null si el contenido no es parseable.</summary>
        public static string Parse(string formXml)
        {
            if (string.IsNullOrWhiteSpace(formXml)) return null;
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(formXml);
                var sb = new StringBuilder();
                Walk(doc.DocumentElement, 0, sb);
                var result = sb.ToString().TrimEnd();
                return result.Length <= MaxOutputChars
                    ? result
                    : result.Substring(0, MaxOutputChars) + "\n… [truncado]";
            }
            catch (Exception)
            {
                // Contenido no-XML (EditableContent HTML u otro formato): no hay layout parseable.
                return null;
            }
        }

        private static void Walk(XmlElement el, int depth, StringBuilder sb)
        {
            if (el == null || sb.Length > MaxOutputChars * 2) return;

            var attrs = InterestingAttrs
                .Select(a => el.GetAttribute(a))
                .Where(v => !string.IsNullOrEmpty(v))
                .Distinct()
                .ToList();

            var text = el.ChildNodes.OfType<XmlText>()
                .Select(t => t.Value?.Trim())
                .FirstOrDefault(t => !string.IsNullOrEmpty(t));
            if (!string.IsNullOrEmpty(text) && text.Length <= 60) attrs.Add("\"" + text + "\"");

            sb.Append(new string(' ', depth * 2)).Append(el.Name);
            if (attrs.Count > 0) sb.Append(" [").Append(string.Join(", ", attrs)).Append(']');
            sb.AppendLine();

            foreach (XmlNode child in el.ChildNodes)
                if (child is XmlElement ce)
                    Walk(ce, depth + 1, sb);
        }
    }
}
