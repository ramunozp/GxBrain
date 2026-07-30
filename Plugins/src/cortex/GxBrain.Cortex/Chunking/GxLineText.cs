using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Chunking
{
    // Convención ÚNICA de partido/unido de líneas compartida por BlockStructureMapper (que numera
    // los bloques) y BlockAssembler (que después empalma sobre esos mismos números de línea). Deben
    // usar exactamente el mismo criterio de split — si no, un StartLine/EndLine calculado por el
    // mapper ya no apunta a la línea correcta cuando el assembler reconstruye el buffer.
    //
    // Normaliza \r\n y \r sueltos a \n antes de partir — el contenido reensamblado siempre queda con
    // fin de línea \n (GeneXus Save() no depende del estilo de fin de línea del string en memoria).
    public static class GxLineText
    {
        public static string[] SplitLines(string content)
        {
            content = content ?? string.Empty;
            if (content.Length == 0) return new[] { string.Empty };
            var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
            return normalized.Split('\n');
        }

        public static string JoinLines(IEnumerable<string> lines) => string.Join("\n", lines);

        public static List<string> SplitLinesList(string content) => SplitLines(content).ToList();
    }
}
