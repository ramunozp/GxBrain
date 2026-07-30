using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Cortex.Chunking;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Chunking
{
    // Una edición a aplicar sobre el buffer: reemplaza las líneas [StartLine, EndLine] (1-based,
    // inclusive, en la numeración ORIGINAL previa a esta corrida) por 'NewText'. Si EndLine <
    // StartLine, es una INSERCIÓN pura (no se borra ninguna línea original) antes de StartLine —
    // así se unifica "reemplazar bloque" e "insertar bloque nuevo" (ChunkInsertion) en un solo tipo.
    public sealed class BlockEdit
    {
        public int StartLine { get; }
        public int EndLine { get; }
        public string NewText { get; }

        public BlockEdit(int startLine, int endLine, string newText)
        {
            StartLine = startLine;
            EndLine   = endLine;
            NewText   = newText ?? string.Empty;
        }

        public static BlockEdit Replace(ChunkTarget target, string newText) =>
            new BlockEdit(target.StartLine, target.EndLine, newText);

        public static BlockEdit Insert(ChunkInsertion insertion, string newText) =>
            new BlockEdit(insertion.AfterLine + 1, insertion.AfterLine, newText);
    }

    // Motor de Costura (CURRENT_TASK_SPEC.md §3.3): dado el contenido ORIGINAL completo de una part
    // y una lista de ediciones puntuales (con líneas referidas a la numeración de ESE original),
    // devuelve el contenido final completo con todas las ediciones empalmadas — recalculando el
    // desplazamiento de línea acumulado a medida que cada edición cambia el tamaño del archivo.
    //
    // El resultado es texto plano completo, listo para viajar como 'content' de un set_part_content
    // normal — el resto del pipeline (diff, rollback, Sentinel) no sabe ni necesita saber que hubo
    // chunking de por medio.
    public static class BlockAssembler
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(BlockAssembler));

        public static string Apply(string originalContent, IEnumerable<BlockEdit> edits)
        {
            var lines = GxLineText.SplitLinesList(originalContent);
            var ordered = (edits ?? Enumerable.Empty<BlockEdit>())
                .OrderBy(e => e.StartLine)
                .ThenBy(e => e.EndLine)
                .ToList();

            int shift = 0;
            foreach (var edit in ordered)
            {
                var newLines = GxLineText.SplitLines(edit.NewText);

                var adjStart = edit.StartLine + shift;
                var adjEnd   = edit.EndLine + shift;

                // Índice 0-based de inicio, saneado contra el tamaño real del buffer vigente (una
                // edición que llega con un rango fuera de rango — por un plan del LLM inconsistente
                // con el índice real — se clampa en vez de tirar una excepción que aborte todo el
                // reensamblado de las demás ediciones válidas).
                var zeroBasedStart = Math.Max(0, Math.Min(adjStart - 1, lines.Count));
                var requestedRemove = Math.Max(0, adjEnd - adjStart + 1);
                var actualRemove = Math.Min(requestedRemove, Math.Max(0, lines.Count - zeroBasedStart));

                if (actualRemove != requestedRemove)
                    Log.Warn($"[BlockAssembler] Edición L{edit.StartLine}-L{edit.EndLine} (ajustada a L{adjStart}-L{adjEnd}) excedía el buffer vigente ({lines.Count} líneas) — recortada a {actualRemove} línea(s) removidas.");

                lines.RemoveRange(zeroBasedStart, actualRemove);
                lines.InsertRange(zeroBasedStart, newLines);

                shift += newLines.Length - actualRemove;
            }

            return GxLineText.JoinLines(lines);
        }
    }
}
