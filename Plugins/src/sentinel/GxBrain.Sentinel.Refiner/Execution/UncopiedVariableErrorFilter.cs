using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Sentinel.Execution
{
    /// <summary>
    /// Filtro acotado de falsos errores del DryRun: cuando una variable real NO pudo copiarse al temporal
    /// de validación (SeedTemporaryWithExistingState), GeneXus la ve mal tipada y reporta errores que el
    /// plan no causó. Se omiten SOLO las líneas de error que:
    ///   (a) mencionan explícitamente '&amp;Nombre' de una variable no copiada, o
    ///   (b) son src0294 / src0216 / src0299 y la línea de código que señalan (Line: N, del part indicado
    ///       en el mensaje) referencia '&amp;Nombre' de una variable no copiada.
    /// Cualquier otra línea se conserva. Lógica pura (sin SDK) — ver UncopiedVariableErrorFilterTests.
    /// </summary>
    public static class UncopiedVariableErrorFilter
    {
        private static readonly HashSet<string> LineScopedCodes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "src0294", "src0216", "src0299" };

        // src0294: texto (Procedure 'X' Source, Line: 25, Char: 20)
        private static readonly Regex ErrorLine = new Regex(
            @"^\s*(?<code>src\d{4})\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Location = new Regex(
            @"\(\s*[^)']*'[^']*'\s+(?<part>\w+)\s*,\s*Line:\s*(?<line>\d+)\s*,\s*Char:\s*\d+\s*\)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Devuelve el texto filtrado, o null si TODAS las líneas de error (srcNNNN) quedaron omitidas
        /// (es decir, no queda ningún error real). Si no se omitió nada, devuelve 'error' sin cambios.
        /// 'sourceByPart': contenido del part por etiqueta del mensaje ("Source", "Rules", "Events"); puede ser null.
        /// 'omitted' recibe las líneas descartadas (para el log).
        /// </summary>
        public static string Filter(string error, ISet<string> uncopiedVariables,
            IDictionary<string, string> sourceByPart, List<string> omitted)
        {
            if (string.IsNullOrEmpty(error) || uncopiedVariables == null || uncopiedVariables.Count == 0)
                return error;

            var lines = error.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var kept = new List<string>();
            int omittedCount = 0, remainingErrors = 0;

            foreach (var line in lines)
            {
                var m = ErrorLine.Match(line);
                if (!m.Success) { kept.Add(line); continue; }

                if (ShouldOmit(line, m.Groups["code"].Value, uncopiedVariables, sourceByPart))
                {
                    omittedCount++;
                    omitted?.Add(line.Trim());
                    continue;
                }
                remainingErrors++;
                kept.Add(line);
            }

            if (omittedCount == 0) return error;
            if (remainingErrors == 0) return null;
            return string.Join("\n", kept);
        }

        private static bool ShouldOmit(string line, string code, ISet<string> uncopied,
            IDictionary<string, string> sourceByPart)
        {
            foreach (var v in uncopied)
                if (ReferencesVariable(line, v)) return true;

            if (!LineScopedCodes.Contains(code) || sourceByPart == null) return false;

            var loc = Location.Match(line);
            if (!loc.Success) return false;
            if (!sourceByPart.TryGetValue(loc.Groups["part"].Value, out var text) || string.IsNullOrEmpty(text))
                return false;
            if (!int.TryParse(loc.Groups["line"].Value, out var n) || n < 1) return false;

            var srcLines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (n > srcLines.Length) return false;
            var srcLine = srcLines[n - 1];
            foreach (var v in uncopied)
                if (ReferencesVariable(srcLine, v)) return true;
            return false;
        }

        // '&Nombre' como identificador completo, sin distinguir mayúsculas (GeneXus no las distingue).
        public static bool ReferencesVariable(string text, string variableName)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(variableName)) return false;
            var name = variableName.TrimStart('&');
            return Regex.IsMatch(text, "&" + Regex.Escape(name) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);
        }
    }
}
