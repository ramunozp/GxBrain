using System.Collections.Generic;

namespace GxBrain.Cortex.Chunking
{
    // Tipo de bloque reconocido por BlockStructureMapper. Ver CURRENT_TASK_SPEC.md §3.1 para el
    // criterio de reconocimiento exacto de cada uno.
    public enum CodeBlockKind
    {
        Sub,
        Event,
        ForEach,
        DoCase,
        If,
        Rule,
        // Tramo de líneas que no cae dentro de ningún bloque reconocido (código suelto entre dos
        // bloques, declaraciones sueltas) — así el índice cubre el 100% del archivo, sin huecos.
        Loose
    }

    // Un bloque lógico de una part GeneXus (SourcePart/EventsPart/RulesPart), con su rango de
    // líneas 1-based inclusive sobre el texto de esa part. Inmutable una vez creado por el mapper.
    public sealed class CodeBlock
    {
        public CodeBlockKind Kind { get; }

        // Nombre del Sub/Event, o null para bloques sin nombre propio (ForEach/DoCase/If/Loose/Rule).
        public string Label { get; }

        public int StartLine { get; }
        public int EndLine { get; }

        // Índice (en la lista devuelta por el mapper) del bloque que lo contiene, o null si es de
        // nivel superior. La v1 solo distingue un nivel de anidamiento — ver CURRENT_TASK_SPEC.md §3.6.
        public int? ParentIndex { get; }

        public CodeBlock(CodeBlockKind kind, string label, int startLine, int endLine, int? parentIndex = null)
        {
            Kind = kind;
            Label = label;
            StartLine = startLine;
            EndLine = endLine;
            ParentIndex = parentIndex;
        }

        public int LineCount => EndLine - StartLine + 1;

        public override string ToString()
        {
            var lbl = string.IsNullOrEmpty(Label) ? "" : $" '{Label}'";
            return $"{Kind}{lbl} L{StartLine}-L{EndLine}";
        }
    }

    // Índice completo de una part: lista ordenada por StartLine + el texto original que la generó
    // (necesario para que BlockAssembler pueda extraer/empalmar por offset de línea sin releer nada).
    public sealed class BlockIndex
    {
        public IReadOnlyList<CodeBlock> Blocks { get; }
        public string OriginalContent { get; }
        public int TotalLines { get; }

        public BlockIndex(IReadOnlyList<CodeBlock> blocks, string originalContent, int totalLines)
        {
            Blocks = blocks;
            OriginalContent = originalContent;
            TotalLines = totalLines;
        }

        // Representación compacta para mandar al LLM en el Paso 1 (nunca el contenido, solo el
        // índice — ver CURRENT_TASK_SPEC.md §3.2).
        public string ToCompactListing()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Blocks.Count; i++)
                sb.AppendLine($"{i}: {Blocks[i]}");
            return sb.ToString().TrimEnd();
        }
    }
}
