using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Grafo de relaciones de 1er nivel de la KB: hijos = referencias salientes del objeto;
    /// padres = objetos que lo referencian. Lógica pura.
    /// </summary>
    public class RelationGraph
    {
        private readonly Dictionary<string, List<string>> _children;
        private readonly Dictionary<string, List<string>> _parents;

        private RelationGraph(Dictionary<string, List<string>> children, Dictionary<string, List<string>> parents)
        {
            _children = children;
            _parents = parents;
        }

        public IReadOnlyList<string> ChildrenOf(string name)
            => _children.TryGetValue(name, out var l) ? l : new List<string>();

        public IReadOnlyList<string> ParentsOf(string name)
            => _parents.TryGetValue(name, out var l) ? l : new List<string>();

        /// <summary>Proyección serializable del grafo (para persistir como kb-relations.json).</summary>
        public RelationData ToData()
        {
            var d = new RelationData();
            foreach (var kv in _children) d.Children[kv.Key] = new List<string>(kv.Value);
            foreach (var kv in _parents)  d.Parents[kv.Key]  = new List<string>(kv.Value);
            return d;
        }

        public static RelationGraph Build(IEnumerable<KbObjectInfo> objects)
        {
            var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var parents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            // Sets paralelos para deduplicar: un nombre puede repetirse (p.ej. Transaction + su Table
            // homónima en GeneXus) y sus referencias se agregarían dos veces sin esto.
            var childSeen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var parentSeen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var o in objects ?? Enumerable.Empty<KbObjectInfo>())
            {
                if (!children.ContainsKey(o.Name))
                {
                    children[o.Name] = new List<string>();
                    childSeen[o.Name] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }
                foreach (var r in o.References ?? new List<string>())
                {
                    if (string.Equals(r, o.Name, StringComparison.OrdinalIgnoreCase)) continue; // self
                    if (childSeen[o.Name].Add(r)) children[o.Name].Add(r);

                    if (!parents.ContainsKey(r))
                    {
                        parents[r] = new List<string>();
                        parentSeen[r] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }
                    if (parentSeen[r].Add(o.Name)) parents[r].Add(o.Name);
                }
            }
            return new RelationGraph(children, parents);
        }
    }
}
