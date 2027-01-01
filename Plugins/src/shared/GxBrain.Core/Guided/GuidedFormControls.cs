using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

namespace GxBrain.Core.Guided
{
    /// <summary>Control de un formulario (set_webform_content) leído del XML: tipo, nombre, variable y etiqueta.</summary>
    public sealed class GuidedFormControl
    {
        public string Tag { get; set; }
        public string Control { get; set; }
        public string Variable { get; set; }
        public string Label { get; set; }
    }

    /// <summary>
    /// Extrae los controles de un XML de formulario para listarlos en la guía (no se pega el XML).
    /// Un control enlazado a una variable usa attribute="&amp;Variable" y labelCaption; el resto, controlName y caption.
    /// Función pura: sin dependencias del SDK.
    /// </summary>
    public static class GuidedFormControls
    {
        // Contenedores de diseño: no son controles que el usuario configure.
        private static readonly HashSet<string> Layout = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "GxMultiForm", "Form", "layout", "detail", "table", "row", "cell" };

        // Controles de mensajes de error: los muestra el propio formulario, no los configura el usuario.
        private const string ErrorViewer = "ErrorViewer";

        private static readonly Regex TagRx = new Regex(@"<([A-Za-z][A-Za-z0-9]*)\s([^>]*)>", RegexOptions.Compiled);
        private static readonly Regex AttrRx = new Regex(@"([A-Za-z][A-Za-z0-9]*)=""([^""]*)""", RegexOptions.Compiled);

        /// <summary>
        /// Controles del formulario, en el orden del XML. Lista vacía si el texto no tiene ninguno. No devuelve
        /// los ErrorViewer, ni los contenedores sin variable ni etiqueta, y una etiqueta repetida sin variable va una sola vez.
        /// </summary>
        public static IList<GuidedFormControl> Parse(string xml)
        {
            var result = new List<GuidedFormControl>();
            if (string.IsNullOrWhiteSpace(xml)) return result;
            var labelsWithoutVariable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in TagRx.Matches(xml))
            {
                var tag = m.Groups[1].Value;
                if (Layout.Contains(tag)) continue;

                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match a in AttrRx.Matches(m.Groups[2].Value))
                    attrs[a.Groups[1].Value] = WebUtility.HtmlDecode(a.Groups[2].Value);

                attrs.TryGetValue("controlName", out var control);
                attrs.TryGetValue("attribute", out var attribute);
                var variable = string.IsNullOrWhiteSpace(attribute) ? null : attribute.TrimStart('&');
                if (control == null && variable == null) continue;
                if (string.Equals(tag, ErrorViewer, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(control, ErrorViewer, StringComparison.OrdinalIgnoreCase)) continue;

                attrs.TryGetValue("labelCaption", out var label);
                if (string.IsNullOrWhiteSpace(label)) attrs.TryGetValue("caption", out label);
                label = string.IsNullOrWhiteSpace(label) ? null : label;

                // Contenedor sin variable ni etiqueta: no es un control que se configure.
                if (variable == null && label == null) continue;
                // Etiqueta repetida sin variable: se lista una sola vez.
                if (variable == null && !labelsWithoutVariable.Add(label)) continue;

                result.Add(new GuidedFormControl
                {
                    Tag = tag,
                    Control = control,
                    Variable = variable,
                    Label = label
                });
            }
            return result;
        }
    }
}
