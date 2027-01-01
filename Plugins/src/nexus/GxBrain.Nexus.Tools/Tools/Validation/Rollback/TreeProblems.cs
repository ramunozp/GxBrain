using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Nodo de un objeto en el árbol del KB Explorer.</summary>
    public sealed class TreeEntry
    {
        /// <summary>Identifica al nodo padre: los repetidos se buscan entre hermanos.</summary>
        public string Parent { get; set; }
        public Guid Guid { get; set; }
        public string Name { get; set; }
        public bool Exists { get; set; }
    }

    /// <summary>Qué está mal en los nodos del árbol. Lógica pura.</summary>
    public static class TreeProblems
    {
        public static IEnumerable<string> Find(IEnumerable<TreeEntry> entries)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (!e.Exists) yield return $"Árbol: nodo de un objeto que no existe en la KB: '{e.Name}'.";
                if (!seen.Add(e.Parent + "/" + e.Guid)) yield return $"Árbol: nodo repetido: '{e.Name}'.";
            }
        }
    }
}
