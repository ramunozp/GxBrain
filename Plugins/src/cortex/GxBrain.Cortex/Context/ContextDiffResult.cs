using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Resultado de comparar dos snapshots de contexto de la KB:
    /// objetos agregados, eliminados y modificados.
    /// </summary>
    public class ContextDiffResult
    {
        public IReadOnlyList<KbContextEntry> Added { get; }
        public IReadOnlyList<KbContextEntry> Removed { get; }
        public IReadOnlyList<KbContextEntry> Modified { get; }

        public ContextDiffResult(
            IReadOnlyList<KbContextEntry> added,
            IReadOnlyList<KbContextEntry> removed,
            IReadOnlyList<KbContextEntry> modified)
        {
            Added = added;
            Removed = removed;
            Modified = modified;
        }

        public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || Modified.Count > 0;
    }
}
