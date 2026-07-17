using System.Text;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Va a la causa raíz de la mayoría de los diagramas D2 rotos: la paleta de colores
    /// (classes: { ui/logica/datos/... }) es SIEMPRE la misma, fija, y sin embargo se le pedía al
    /// LLM que la escribiera a mano en cada diagrama — y la escribía mal con frecuencia ("classes
    /// must be declared at a board root scope" cuando la anidaba dentro de un sequence_diagram,
    /// "unexpected text after quoted string" cuando ponía style.fill y style.stroke en la misma
    /// línea). Cada bloque roto entraba al ciclo de reparación de D2RepairService, y ahí es donde
    /// apareció el bug real de 2026-07-16 (el LLM devolvía una EXPLICACIÓN del error como si fuera
    /// el diagrama — ver funcional_diagrama_15.svg, "Reasignación masiva de atracciones a nueva
    /// categoría"). Ese bug se mitigó con un chequeo estructural en D2RepairService, pero la causa
    /// raíz es esta: si el LLM nunca tuviera que escribir 'classes: {...}' a mano, esa categoría
    /// entera de errores desaparece y el ciclo de reparación casi no se necesita.
    ///
    /// Esta clase corre ANTES de D2Validator/D2RepairService: por cada bloque ```d2```, saca
    /// cualquier 'classes: { ... }' que el LLM haya escrito (esté bien o mal) y, si el bloque usa
    /// 'class: nombreClase' para alguna de las 6 clases de la paleta, le antepone el bloque
    /// canónico (idéntico al que describe la instrucción COLORES de GenerateKbDocumentationTool).
    /// </summary>
    internal static class D2ClassesNormalizer
    {
        // font-color blanco SOLO para shapes con título de cabecera propio (sql_table, class) —
        // ahí el título toma el color de texto del tema si no se fuerza, ilegible sobre el fondo
        // de color (bug real 2026-07-16, tecnico.html: el LLM ignoró la instrucción de pegar
        // dataModelDiagram tal cual y escribió su propio 'shape: sql_table' a mano, sin
        // font-color — mismo síntoma que el bug original, esta vez en un diagrama distinto).
        // En contenedores comunes (C4, casos de uso, etc.) NO se fuerza: el texto va sobre el
        // fondo pastel completo, no sobre una franja de cabecera, y blanco ahí sería ilegible.
        private const string CanonicalClassesPlain =
            "classes: {\n" +
            "  ui: { style.fill: \"#ffe6cc\"; style.stroke: \"#ff6d00\" }\n" +
            "  logica: { style.fill: \"#fff3bf\"; style.stroke: \"#f08c00\" }\n" +
            "  datos: { style.fill: \"#cfe8ff\"; style.stroke: \"#1c64f2\" }\n" +
            "  vistas: { style.fill: \"#d3f9d8\"; style.stroke: \"#2f9e44\" }\n" +
            "  automatizacion: { style.fill: \"#ffd8a8\"; style.stroke: \"#e8590c\" }\n" +
            "  externos: { style.fill: \"#f1f3f5\"; style.stroke: \"#868e96\" }\n" +
            "}\n";

        private const string CanonicalClassesWithHeaderTitle =
            "classes: {\n" +
            "  ui: { style.fill: \"#ffe6cc\"; style.stroke: \"#ff6d00\"; style.font-color: \"#ffffff\" }\n" +
            "  logica: { style.fill: \"#fff3bf\"; style.stroke: \"#f08c00\"; style.font-color: \"#ffffff\" }\n" +
            "  datos: { style.fill: \"#cfe8ff\"; style.stroke: \"#1c64f2\"; style.font-color: \"#ffffff\" }\n" +
            "  vistas: { style.fill: \"#d3f9d8\"; style.stroke: \"#2f9e44\"; style.font-color: \"#ffffff\" }\n" +
            "  automatizacion: { style.fill: \"#ffd8a8\"; style.stroke: \"#e8590c\"; style.font-color: \"#ffffff\" }\n" +
            "  externos: { style.fill: \"#f1f3f5\"; style.stroke: \"#868e96\"; style.font-color: \"#ffffff\" }\n" +
            "}\n";

        private static readonly Regex D2BlockRx = new Regex("```d2(.*?)```", RegexOptions.Singleline);
        private static readonly Regex ClassRefRx =
            new Regex(@"\bclass:\s*(ui|logica|datos|vistas|automatizacion|externos)\b");
        private static readonly Regex ClassesKeywordRx = new Regex(@"\bclasses\s*:\s*\{");
        private static readonly Regex HeaderTitleShapeRx =
            new Regex(@"\bshape\s*:\s*(sql_table|class)\b");

        public static string Normalize(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;

            return D2BlockRx.Replace(markdown, m =>
            {
                var code = m.Groups[1].Value;
                var withoutClasses = StripClassesBlock(code);
                var usesPalette = ClassRefRx.IsMatch(withoutClasses);
                if (!usesPalette) return "```d2" + withoutClasses + "```";

                var canonical = HeaderTitleShapeRx.IsMatch(withoutClasses)
                    ? CanonicalClassesWithHeaderTitle
                    : CanonicalClassesPlain;
                return "```d2\n" + canonical + withoutClasses + "```";
            });
        }

        /// <summary>
        /// Saca CUALQUIER bloque 'classes: { ... }' que el LLM haya escrito, contando llaves para
        /// encontrar el cierre real (un regex simple no alcanza porque el bloque tiene llaves
        /// anidadas por cada clase). Si el bloque está malformado (llaves desbalanceadas) se deja
        /// el texto tal cual — el validador de D2 lo va a marcar roto de todas formas, pero al
        /// menos no rompe esta normalización.
        /// </summary>
        private static string StripClassesBlock(string code)
        {
            var result = code;
            while (true)
            {
                var m = ClassesKeywordRx.Match(result);
                if (!m.Success) break;

                var openBraceIdx = result.IndexOf('{', m.Index);
                if (openBraceIdx < 0) break;

                var depth = 0;
                var closeIdx = -1;
                for (var i = openBraceIdx; i < result.Length; i++)
                {
                    if (result[i] == '{') depth++;
                    else if (result[i] == '}')
                    {
                        depth--;
                        if (depth == 0) { closeIdx = i; break; }
                    }
                }
                if (closeIdx < 0) break;   // desbalanceado — no tocar, que lo marque D2Validator

                result = result.Substring(0, m.Index) + result.Substring(closeIdx + 1);
            }
            return result;
        }
    }
}
