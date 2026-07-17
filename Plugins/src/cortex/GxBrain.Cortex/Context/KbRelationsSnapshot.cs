using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Relaciones de 1er nivel de un objeto, ya resueltas (no vuelve a tocar la KB).</summary>
    public class KbRelationsSnapshot
    {
        public IReadOnlyList<string> Children { get; }
        public IReadOnlyList<string> Parents { get; }

        public KbRelationsSnapshot(IReadOnlyList<string> children, IReadOnlyList<string> parents)
        {
            Children = children ?? new List<string>();
            Parents = parents ?? new List<string>();
        }
    }
}
