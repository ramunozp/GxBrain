using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Resultado de armar el contexto de la KB.</summary>
    public class ContextBuildResult
    {
        public IReadOnlyList<KbContextEntry> Entries { get; }
        public IReadOnlyList<KbInventoryItem> Inventory { get; }
        public KbManifest Manifest { get; }
        public RelationGraph Relations { get; }

        public ContextBuildResult(IReadOnlyList<KbContextEntry> entries, IReadOnlyList<KbInventoryItem> inventory,
            KbManifest manifest, RelationGraph relations)
        {
            Entries = entries;
            Inventory = inventory;
            Manifest = manifest;
            Relations = relations;
        }
    }
}
