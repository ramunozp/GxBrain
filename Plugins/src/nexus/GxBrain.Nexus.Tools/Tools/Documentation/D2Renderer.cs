using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Renderiza cada bloque ```d2``` de un reporte YA VALIDADO/REPARADO a SVG (server-side, con
    /// d2.exe) y arma un markdown APARTE listo para el visor HTML — el .md guardado en disco
    /// conserva el código D2 fuente (portable/editable); esta clase solo se usa para generar el
    /// contenido del .html.
    ///
    /// Animación de flujo: DocumentationPipeline marca las secciones de secuencia/proceso/
    /// dependencias con el comentario '&lt;!--d2:flow--&gt;' inmediatamente antes del fence (ver
    /// Section.IsFlowSection) — esta clase lo detecta para decidir qué diagramas animar, y lo
    /// quita del HTML final (el comentario SÍ queda en el .md guardado, es invisible al
    /// renderizarse como markdown).
    /// </summary>
    internal static class D2Renderer
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(D2Renderer));

        private const string FlowMarker = "<!--d2:flow-->";

        // Un solo pase, en el orden REAL del documento (marcado o no) — antes esto se hacía en
        // dos pases separados (primero todos los marcados, después todos los sin marcar), lo que
        // desalineaba el índice de "Diagrama N" respecto al orden real y, más importante, respecto
        // a la numeración de RenderAllToSvgList (que sí recorre en un solo pase) — el nombre de
        // archivo .svg mostrado como pie de foto habría podido no corresponder al diagrama real
        // (bug encontrado 2026-07-16 al agregar esa referencia). El grupo "flow" indica si matcheó
        // el marcador delante del fence.
        private static readonly Regex D2BlockRx =
            new Regex("(?<flow>" + Regex.Escape(FlowMarker) + @"\s*)?```d2(?<code>.*?)```", RegexOptions.Singleline);

        private static readonly Regex PlainD2BlockRx =
            new Regex("```d2(.*?)```", RegexOptions.Singleline);

        // El <svg> raíz que devuelve 'd2 --no-xml-tag' NO trae width/height (solo viewBox) — el
        // <svg> anidado adentro sí los trae, pero la regla CSS '.diagram-canvas svg { height:auto }'
        // del visor le pisa el tamaño a AMBOS (es un selector descendiente, no solo al externo).
        // Sin tamaño explícito el navegador lo colapsa a 0 y el diagrama queda invisible (bug
        // real reproducido 2026-07-15/16: la caja del visor aparecía vacía, sin ningún error).
        // Un 'style' inline gana por especificidad a la regla de clase del visor.
        private static readonly Regex OuterSvgOpenTagRx =
            new Regex(@"<svg\b(?![^>]*\bstyle=)[^>]*\bviewBox=""[\d.-]+\s+[\d.-]+\s+(?<w>[\d.]+)\s+(?<h>[\d.]+)""[^>]*>",
                RegexOptions.Singleline);

        /// <summary>
        /// Devuelve el markdown con cada bloque ```d2``` reemplazado por su SVG ya renderizado
        /// (embebido inline en un &lt;div&gt;). Si d2.exe no está disponible, o un bloque puntual
        /// falla al renderizar, ese bloque queda TAL CUAL (fenced code) — marked.js lo muestra
        /// como texto de código en vez de romper el reporte. reportName se usa para el pie de foto
        /// con el nombre del .svg correspondiente en la carpeta SVG/ (mismo índice/orden que
        /// RenderAllToSvgList — ver comentario en D2BlockRx). Ya NO recibe sketch/shadow: el
        /// estilo dibujado a mano y el tema de color se eligen por diagrama con los selectores del
        /// toolbar (pedido explícito 2026-07-16, como play.d2lang.com), no como opción global al
        /// pedir el reporte — ver RenderBlock. El efecto de sombra pasó a ser un toggle CSS puro
        /// en el visor (.diagram-canvas.shadow-on), ya no se hornea en el SVG aquí.
        /// </summary>
        public static string RenderForHtml(string markdown, string reportName)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;

            var d2Exe = D2Runner.FindD2Exe();
            if (d2Exe == null)
            {
                Log.Warn("D2Renderer: d2.exe no encontrado — los bloques D2 quedan como código sin renderizar en el visor.");
                return markdown;
            }

            int index = -1;
            return D2BlockRx.Replace(markdown, m =>
            {
                index++;
                var animate = m.Groups["flow"].Success;
                return RenderBlock(d2Exe, m.Groups["code"].Value, index, animate, reportName);
            });
        }

        /// <summary>
        /// Renderiza cada bloque ```d2``` del reporte a SVG suelto, en orden — para exportar a
        /// Word/Confluence (TryExportDiagramSvgs). Sin animación (son archivos estáticos). Los
        /// bloques que fallan al renderizar se omiten de la lista (best-effort).
        /// </summary>
        public static List<string> RenderAllToSvgList(string markdown, bool sketch = false, bool shadow = false)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(markdown)) return result;

            var d2Exe = D2Runner.FindD2Exe();
            if (d2Exe == null) return result;

            var withoutMarkers = markdown.Replace(FlowMarker, "");
            var matches = PlainD2BlockRx.Matches(withoutMarkers);
            int index = -1;
            foreach (Match m in matches)
            {
                index++;
                var svg = D2Runner.RenderSvg(d2Exe, m.Groups[1].Value, "svg" + index, sketch);
                if (svg == null) continue;
                svg = NormalizeSvgForEmbedding(svg);
                if (shadow) svg = D2ShadowEffect.AddShadow(svg);
                result.Add(svg);
            }
            return result;
        }

        /// <summary>
        /// 1) Fija width/height inline en el &lt;svg&gt; raíz (ver OuterSvgOpenTagRx) — sin esto
        /// la regla CSS del visor lo colapsa a tamaño 0 y el diagrama queda invisible.
        /// 2) Saca líneas en blanco: D2 devuelve el SVG "pretty-printed" (con saltos de línea y
        /// alguna línea vacía) — al embeberlo crudo dentro de un bloque HTML de markdown, una
        /// línea en blanco CORTA el bloque ahí (regla de CommonMark: un bloque HTML termina en la
        /// primera línea vacía) y todo lo que sigue se reprocesa como markdown normal, rompiendo
        /// las etiquetas del SVG (bug real reproducido 2026-07-15/16: el diagrama aparecía vacío
        /// sin ningún error — faltaban justo los &lt;rect&gt;/&lt;path&gt; que venían después de
        /// esa línea en blanco).
        /// </summary>
        private static string NormalizeSvgForEmbedding(string svg)
        {
            var m = OuterSvgOpenTagRx.Match(svg);
            if (m.Success)
            {
                var w = m.Groups["w"].Value;
                var h = m.Groups["h"].Value;
                var insertAt = m.Index + m.Length - 1;   // justo antes del '>' de cierre del tag
                svg = svg.Substring(0, insertAt) +
                      $" style=\"width:{w}px;height:{h}px\"" +
                      svg.Substring(insertAt);
            }

            var lines = svg.Replace("\r\n", "\n").Split('\n');
            var sb = new System.Text.StringBuilder(svg.Length);
            foreach (var line in lines)
                if (line.Trim().Length > 0) sb.Append(line).Append('\n');
            return sb.ToString();
        }

        // Un solo tema fijo (pedido explícito 2026-07-16: la lista completa de 18 temas
        // multiplicaba cada diagrama x18 — un reporte técnico llegó a pesar 23-24MB, imposible
        // de abrir cómodo). El de exportación a Word/Confluence (RenderAllToSvgList) sigue usando
        // el tema 0 (default) — ahí no hay selector interactivo, es aparte.
        private static readonly (int Id, string Label)[] Themes =
        {
            (105, "Buttered Toast"),
        };

        // sketch=false/true: antes era una única opción global elegida al pedir el reporte; ahora
        // se renderizan AMBOS estados por diagrama (igual que los temas) y un selector en el
        // toolbar cambia cuál se ve — sin esto, cambiar de tema y de estilo (normal/sketch)
        // requeriría dos generaciones de reporte distintas.
        private static readonly bool[] SketchStates = { false, true };

        // Misma estructura .diagram/.diagram-toolbar/.diagram-viewport/.diagram-canvas que
        // report-template.html ya usaba para los diagramas Mermaid — el JS de zoom/pan/pantalla
        // completa (attachControls) es genérico sobre cualquier SVG dentro de esa estructura, así
        // que armarla aquí directo evita tocar el JS del visor para D2.
        private static string RenderBlock(string d2Exe, string code, int index, bool animate, string reportName)
        {
            var variantsHtml = new StringBuilder();
            var successThemes = new List<(int Id, string Label)>();
            var gotDefaultVariant = false;   // tema 0 + sketch=false: el que queda visible al abrir

            foreach (var theme in Themes)
            {
                var themeOk = false;
                foreach (var sketch in SketchStates)
                {
                    var salt = "b" + index + "_t" + theme.Id + (sketch ? "_s" : "_n");
                    var svg = D2Runner.RenderSvg(d2Exe, code, salt, sketch, theme.Id);
                    if (svg == null) continue;   // best-effort: una combinación puntual puede fallar sin tirar el resto
                    svg = NormalizeSvgForEmbedding(svg);
                    if (animate) svg = D2FlowAnimator.AddFlowAnimation(svg);

                    var isDefault = theme.Id == 0 && !sketch;
                    var display = (isDefault || !gotDefaultVariant) ? "block" : "none";
                    if (display == "block") gotDefaultVariant = true;

                    variantsHtml.Append("<div class=\"diagram-theme-variant\" data-theme=\"" + theme.Id +
                        "\" data-sketch=\"" + (sketch ? "1" : "0") +
                        "\" style=\"display:" + display + "\">" + svg + "</div>");
                    themeOk = true;
                }
                if (themeOk) successThemes.Add(theme);
            }

            if (successThemes.Count == 0) return "```d2" + code + "```";   // fallback: queda como código, no rompe el reporte

            var optionsHtml = new StringBuilder();
            foreach (var theme in successThemes)
                optionsHtml.Append("<option value=\"" + theme.Id + "\">" + theme.Label + "</option>");

            // Mismo esquema de nombre que TryExportDiagramSvgs (carpeta SVG/) — mismo índice,
            // mismo orden de documento, así el pie de foto siempre apunta al archivo correcto.
            var svgFileName = reportName + "_diagrama_" + (index + 1) + ".svg";

            return "\n<div class=\"diagram\">" +
                "<div class=\"diagram-toolbar\">" +
                "<span>Diagrama " + (index + 1) + "</span><span class=\"spacer\"></span>" +
                "<select class=\"diagram-theme-select\" title=\"Tema de color\">" + optionsHtml + "</select>" +
                "<select class=\"diagram-sketch-select\" title=\"Estilo\">" +
                "<option value=\"0\">SVG normal</option><option value=\"1\">Dibujado a mano (sketch)</option>" +
                "</select>" +
                "<button data-act=\"shadow\" title=\"Sombra\">☁ Sombra</button>" +
                "<button data-act=\"out\" title=\"Alejar\">−</button>" +
                "<button data-act=\"in\" title=\"Acercar\">+</button>" +
                "<button data-act=\"fit\" title=\"Ajustar\">⤢ Ajustar</button>" +
                "<button data-act=\"full\" title=\"Pantalla completa\">⛶ Pantalla completa</button>" +
                "</div>" +
                "<div class=\"diagram-viewport\"><div class=\"diagram-canvas\">" + variantsHtml + "</div>" +
                "<span class=\"diagram-hint\">rueda = zoom · arrastrar = mover</span></div>" +
                "<div class=\"diagram-svg-name\">SVG/" + svgFileName + "</div>" +
                "</div>\n";
        }
    }
}
