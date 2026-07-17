using System.Text;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Otra causa recurrente de diagramas D2 rotos, misma familia que D2ClassesNormalizer: el LLM
    /// le pone 'width'/'height' a un nodo que tiene actores/objetos ADENTRO (un contenedor) — D2
    /// (motor de layout 'dagre', el default) NO permite fijar el tamaño de un contenedor, lo
    /// calcula solo según lo que tiene adentro. Error real 2026-07-16 (KB TravelAgency_GX16Course,
    /// diagrama de contexto C4): 'Object "TravelAgency" has attribute "width" and/or "height" set,
    /// but layout engine "dagre" does not support dimensions set on containers'.
    ///
    /// Reforzar la instrucción del prompt ayuda pero no garantiza nada (mismo aprendizaje que
    /// D2ClassesNormalizer — un LLM puede ignorar una instrucción de texto). Esta clase corre
    /// junto a D2ClassesNormalizer, ANTES de validar: por cada bloque 'nombre: { ... }' que tenga
    /// al menos un hijo adentro (otro objeto anidado, o una conexión '->'), saca cualquier línea
    /// 'width: N' / 'height: N' que encuentre — sin necesidad de que el LLM haya escrito nada
    /// distinto, listo para cualquier objeto futuro que caiga en el mismo error, no solo
    /// "TravelAgency".
    /// </summary>
    internal static class D2ContainerDimensionNormalizer
    {
        private static readonly Regex D2BlockRx = new Regex("```d2(.*?)```", RegexOptions.Singleline);
        private static readonly Regex NodeOpenRx = new Regex(@"[\w""][^\n{}]*?:\s*\{");
        private static readonly Regex WidthHeightLineRx =
            new Regex(@"^[ \t]*(width|height)\s*:\s*[\d.]+[ \t]*\r?\n?", RegexOptions.Multiline);

        // Propiedades de un shape "hoja" (sin hijos) — width/height sí son válidas ahí, por eso
        // NO se sacan de estas líneas. Si después de sacar todas estas líneas conocidas queda
        // CUALQUIER otra cosa (un bloque anidado 'x: {', un hijo declarado sin propiedades como
        // 'ModuleA' solo, una conexión '->'), ese nodo tiene hijos → es un contenedor → dagre no
        // permite width/height ahí. Verificado con d2.exe: un nodo con hijos + width/height
        // reproduce el error real; con esta detección + el strip, compila.
        private static readonly Regex KnownLeafPropertyLineRx = new Regex(
            @"^[ \t]*(shape|label|width|height|near|tooltip|icon|link|class|direction|style\.[\w-]+)\s*:.*$",
            RegexOptions.Multiline);

        private static bool HasChild(string inner)
        {
            var stripped = KnownLeafPropertyLineRx.Replace(inner, "");
            return stripped.Trim().Length > 0;
        }

        public static string Normalize(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;
            return D2BlockRx.Replace(markdown, m => "```d2" + StripDimensionsFromContainers(m.Groups[1].Value) + "```");
        }

        private static string StripDimensionsFromContainers(string code)
        {
            var sb = new StringBuilder();
            var pos = 0;
            while (true)
            {
                var m = NodeOpenRx.Match(code, pos);
                if (!m.Success)
                {
                    sb.Append(code, pos, code.Length - pos);
                    break;
                }

                var openBraceIdx = m.Index + m.Length - 1;
                var depth = 0;
                var closeIdx = -1;
                for (var i = openBraceIdx; i < code.Length; i++)
                {
                    if (code[i] == '{') depth++;
                    else if (code[i] == '}')
                    {
                        depth--;
                        if (depth == 0) { closeIdx = i; break; }
                    }
                }

                if (closeIdx < 0)
                {
                    sb.Append(code, pos, code.Length - pos);
                    break;
                }

                sb.Append(code, pos, openBraceIdx - pos + 1);   // hasta e incluyendo el '{' de apertura
                var inner = code.Substring(openBraceIdx + 1, closeIdx - openBraceIdx - 1);
                if (HasChild(inner))
                    inner = WidthHeightLineRx.Replace(inner, "");
                // recursión: adentro puede haber otros contenedores con el mismo problema
                inner = StripDimensionsFromContainers(inner);

                sb.Append(inner).Append('}');
                pos = closeIdx + 1;
            }
            return sb.ToString();
        }
    }
}
