using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Orden de las acciones de código respecto de lo que mencionan: una regla, evento o source que llama a un
    /// objeto (o accede a un atributo) que la lista crea o modifica más adelante pasa al final. Lo mismo una
    /// variable basada en un atributo que se agrega después, junto con el código del objeto que la declara.
    /// </summary>
    public static class CallOrdering
    {
        public static List<ToolCallEntry> DeferCalls(List<ToolCallEntry> actions)
        {
            if (actions == null) return null;
            var names = TargetNames(actions);
            var calls = actions.Where(a => a != null).Distinct().ToDictionary(a => a, a => CalledBy(a, names));

            var moved = new List<ToolCallEntry>();
            var waiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // objetos con variables atrasadas
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null) continue;
                var later = actions.Skip(i + 1).Where(x => x != null).ToList();
                var owner = ActionTarget.NameOf(a) ?? "";
                if (!CodeReferences.WritesCode(a))
                {
                    if (ActionTarget.BasedOnAttributeName(a) is string based && later.Any(x => Makes(x, based)))
                    {
                        moved.Add(a);
                        waiting.Add(owner);
                    }
                    continue;
                }
                var data = new HashSet<string>(CodeReferences.DataIdentifiers(CodeReferences.CodeOf(a)),
                    StringComparer.OrdinalIgnoreCase);
                bool early = waiting.Contains(owner) || later.Any(x => calls[a].Contains(ActionTarget.NameOf(x) ?? "")
                    || (ActionTarget.AutoKeyAttributeName(x) is string key && data.Contains(key))
                    || (ActionTarget.AddedAttributeName(x) is string added && data.Contains(added)));
                if (early) moved.Add(a);
            }
            if (moved.Count == 0) return actions;

            // Quien llama a un objeto con acciones atrasadas se atrasa también.
            var late = new HashSet<ToolCallEntry>(moved);
            bool changed = true;
            while (changed)
            {
                var pending = late.Select(x => ActionTarget.NameOf(x) ?? "").ToList();
                changed = false;
                foreach (var a in actions)
                    if (a != null && !late.Contains(a) && calls[a].Overlaps(pending))
                        changed |= late.Add(a);
            }

            var depth = CallDepths(actions, names);
            return actions.Where(a => !late.Contains(a))
                .Concat(actions.Where(late.Contains).OrderBy(a => Depth(depth, a)))
                .ToList();
        }

        // true si la acción hace existir el atributo (clave automática o atributo agregado).
        private static bool Makes(ToolCallEntry action, string attribute)
            => string.Equals(ActionTarget.AutoKeyAttributeName(action), attribute, StringComparison.OrdinalIgnoreCase)
               || string.Equals(ActionTarget.AddedAttributeName(action), attribute, StringComparison.OrdinalIgnoreCase);

        /// <summary>Profundidad de cada objeto en el grafo de llamadas de la lista: el llamado antes que quien llama.</summary>
        public static Dictionary<string, int> CallDepths(IList<ToolCallEntry> actions, ICollection<string> names)
        {
            var graph = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a == null || !(ActionTarget.NameOf(a) is string owner)) continue;
                if (!graph.TryGetValue(owner, out var set))
                    graph[owner] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.UnionWith(CalledBy(a, names));
            }

            var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int Visit(string name)
            {
                if (depth.TryGetValue(name, out var d)) return d;
                if (!visiting.Add(name)) return 0; // llamada circular
                d = graph.TryGetValue(name, out var called) && called.Count > 0 ? called.Max(c => Visit(c) + 1) : 0;
                visiting.Remove(name);
                return depth[name] = d;
            }
            foreach (var name in graph.Keys.ToList()) Visit(name);
            return depth;
        }

        public static int Depth(IDictionary<string, int> depths, ToolCallEntry action)
            => depths.TryGetValue(ActionTarget.NameOf(action) ?? "", out var d) ? d : 0;

        /// <summary>Objetos de 'names', distintos del propio, a los que llama la acción.</summary>
        public static HashSet<string> CalledBy(ToolCallEntry action, ICollection<string> names)
        {
            var own = ActionTarget.NameOf(action);
            return new HashSet<string>(CodeReferences.Calls(CodeReferences.CodeOf(action),
                    names.Where(n => !string.Equals(n, own, StringComparison.OrdinalIgnoreCase))),
                StringComparer.OrdinalIgnoreCase);
        }

        // Objetos invocables que la lista toca.
        private static HashSet<string> TargetNames(IEnumerable<ToolCallEntry> actions)
            => new HashSet<string>(actions.Where(a => a != null && IsCallable(ActionTarget.TypeOf(a)))
                .Select(ActionTarget.NameOf).Where(n => n != null), StringComparer.OrdinalIgnoreCase);

        /// <summary>false para contenedores, dominios, atributos y SubType Groups.</summary>
        public static bool IsCallable(string type)
            => !new[] { "Module", "Folder", "Domain", ActionTarget.AttributeType, ActionTarget.SubtypeGroupType }
                .Contains(type, StringComparer.OrdinalIgnoreCase);
    }
}
