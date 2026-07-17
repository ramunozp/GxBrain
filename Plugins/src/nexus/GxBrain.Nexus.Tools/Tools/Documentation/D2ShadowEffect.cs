using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Agrega sombra a las figuras de un SVG que D2 ya renderizó — CSS puro (filter: drop-shadow),
    /// sin dependencias, embebido inline en el propio SVG. Cada figura de D2 trae la clase
    /// "shape" (verificado inspeccionando el SVG real) — mismo patrón que D2FlowAnimator.
    /// Opción global del reporte (checkbox en la tarjeta del chat, default false — pedido
    /// explícito 2026-07-16).
    /// </summary>
    internal static class D2ShadowEffect
    {
        private const string ShadowCss =
            "<style>.shape{filter:drop-shadow(4px 4px 5px rgba(0,0,0,.35));}</style>";

        private static readonly Regex FirstSvgOpenTagRx = new Regex(@"<svg\b[^>]*>", RegexOptions.Singleline);

        /// <summary>Inserta el CSS de sombra justo después de la etiqueta &lt;svg&gt; de apertura.</summary>
        public static string AddShadow(string svg)
        {
            if (string.IsNullOrEmpty(svg)) return svg;
            var m = FirstSvgOpenTagRx.Match(svg);
            if (!m.Success) return svg;
            return svg.Substring(0, m.Index + m.Length) + ShadowCss + svg.Substring(m.Index + m.Length);
        }
    }
}
