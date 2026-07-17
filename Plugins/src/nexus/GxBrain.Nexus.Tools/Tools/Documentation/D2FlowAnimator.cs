using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Agrega un efecto de "flujo" (puntos/guiones viajando a lo largo de la línea, en el
    /// sentido de la flecha) a las conexiones de un SVG que D2 ya renderizó. D2 no trae esto
    /// nativo — es CSS puro embebido dentro del propio SVG (sin JS, sin dependencias): cada
    /// conexión de D2 es un &lt;path class="connection ..."&gt; dibujado de origen a destino
    /// (verificado inspeccionando el SVG real), así que animar stroke-dashoffset avanza en el
    /// mismo sentido que la flecha (marker-end queda del lado del destino).
    ///
    /// Alcance: solo se llama para diagramas de secuencia/proceso/dependencias (decisión
    /// explícita del usuario — no diagramas estáticos como diccionarios de componentes). Como
    /// D2 no distingue "tipos" de diagrama en su sintaxis (a diferencia de Mermaid), la
    /// clasificación la hace el caller según a qué sección del reporte pertenece el bloque, no
    /// esta clase.
    /// </summary>
    internal static class D2FlowAnimator
    {
        private const string FlowCss =
            "<style>" +
            ".connection{stroke-dasharray:6 4;animation:gxbrain-d2-flow 1.1s linear infinite;}" +
            "@keyframes gxbrain-d2-flow{to{stroke-dashoffset:-10;}}" +
            "</style>";

        private static readonly Regex FirstSvgOpenTagRx = new Regex(@"<svg\b[^>]*>", RegexOptions.Singleline);

        /// <summary>Inserta el CSS de animación justo después de la etiqueta &lt;svg&gt; de apertura.</summary>
        public static string AddFlowAnimation(string svg)
        {
            if (string.IsNullOrEmpty(svg)) return svg;
            var m = FirstSvgOpenTagRx.Match(svg);
            if (!m.Success) return svg;
            return svg.Substring(0, m.Index + m.Length) + FlowCss + svg.Substring(m.Index + m.Length);
        }
    }
}
