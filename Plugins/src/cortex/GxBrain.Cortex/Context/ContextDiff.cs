using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Compara dos snapshots de contexto de la KB (viejo vs nuevo) y determina qué objetos
    /// se agregaron, eliminaron o modificaron. Lógica pura (no toca la KB) — testeable por unit.
    /// </summary>
    public static class ContextDiff
    {
        public static ContextDiffResult Compare(
            IEnumerable<KbContextEntry> oldSnapshot,
            IEnumerable<KbContextEntry> newSnapshot)
        {
            // Clave real = Key (nombre + módulo), no Name solo — GeneXus permite el mismo nombre
            // simple en módulos distintos (objetos DIFERENTES). Ver comentario en KbContextEntry.Key.
            var oldByKey = (oldSnapshot ?? Enumerable.Empty<KbContextEntry>())
                .GroupBy(e => e.Key).Select(g => g.First())   // best-effort: tolera duplicados reales sin crashear
                .ToDictionary(e => e.Key);
            var newByKey = (newSnapshot ?? Enumerable.Empty<KbContextEntry>())
                .GroupBy(e => e.Key).Select(g => g.First())
                .ToDictionary(e => e.Key);

            var added = newByKey.Values
                .Where(e => !oldByKey.ContainsKey(e.Key))
                .ToList();

            var removed = oldByKey.Values
                .Where(e => !newByKey.ContainsKey(e.Key))
                .ToList();

            var modified = newByKey.Values
                .Where(e => oldByKey.TryGetValue(e.Key, out var previous)
                            && previous.Signature != e.Signature)
                .ToList();

            return new ContextDiffResult(added, removed, modified);
        }
    }
}
