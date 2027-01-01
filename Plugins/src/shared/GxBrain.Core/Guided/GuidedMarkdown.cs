using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Core.Guided
{
    /// <summary>Piezas de markdown para la guía: tablas y bloques de código. Sin estado.</summary>
    public static class GuidedMarkdown
    {
        /// <summary>Tabla markdown. Las celdas vacías muestran «—»; los «|» y saltos de línea se escapan.</summary>
        public static string Table(IList<string> headers, IEnumerable<IList<string>> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("| " + string.Join(" | ", headers.Select(Cell)) + " |");
            sb.AppendLine("|" + string.Concat(headers.Select(_ => " --- |")));
            foreach (var row in rows)
                sb.AppendLine("| " + string.Join(" | ", row.Select(Cell)) + " |");
            return sb.ToString();
        }

        /// <summary>Bloque de código genexus con el texto completo, sin recortar.</summary>
        public static string Code(string code, string lang = "genexus")
            => "```" + lang + "\n" + (code ?? "").TrimEnd('\r', '\n') + "\n```\n";

        /// <summary>Una celda de tabla: vacío → «—».</summary>
        public static string Cell(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            return value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}
