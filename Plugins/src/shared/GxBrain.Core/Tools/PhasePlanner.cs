using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>Una fase: los objetos que abarca y sus acciones, en orden de ejecución.</summary>
    public sealed class PhaseUnit
    {
        public List<(string Type, string Name)> Objects { get; } = new List<(string Type, string Name)>();
        public List<ToolCallEntry> Actions { get; } = new List<ToolCallEntry>();
    }

    /// <summary>
    /// Ordena un plan por capas de dependencia: la capa de un objeto es 1 + la mayor capa de los objetos del
    /// plan de los que depende (atributos, subtipos, tipos basados en algo del plan, llamadas y acceso a datos
    /// en el código); los que se
    /// referencian entre sí comparten capa. Cada capa es una fase, partida si supera el tope de objetos.
    /// Módulos, carpetas y dominios no suben de capa: van primeros dentro de la fase. Un SubType Group va en la
    /// fase de la primera Transaction que usa sus subtipos y se ejecuta antes que ella.
    /// </summary>
    public static class PhasePlanner
    {
        public const int DefaultMaxObjectsPerPhase = 8;

        /// <param name="groups">Acciones agrupadas por objeto, en el orden del plan.</param>
        /// <param name="maxObjectsPerPhase">Tope por fase; un ciclo de referencias mayor no se parte.</param>
        public static List<PhaseUnit> Build(IList<(string Type, string Name, List<ToolCallEntry> Actions)> groups,
            int maxObjectsPerPhase = DefaultMaxObjectsPerPhase)
        {
            var result = new List<PhaseUnit>();
            if (groups == null || groups.Count == 0) return result;
            var all = groups.SelectMany(g => g.Actions).ToList();
            var deps = Dependencies(groups);
            var components = StronglyConnected(deps);

            // Cada SubType Group suelto pasa a la primera fase que usa sus subtipos.
            var users = TransitiveGroupUsers(all);
            for (int c = 0; c < components.Count; c++)
            {
                if (components[c].Count != 1) continue;
                var g = groups[components[c][0]];
                if (!IsGroup(g.Type) || !users.TryGetValue(g.Name, out var trns)) continue;
                var target = components.FirstOrDefault(other =>
                    other.Any(i => !IsGroup(groups[i].Type) && trns.Contains(groups[i].Name)));
                if (target == null) continue;
                target.Add(components[c][0]);
                components.RemoveAt(c--);
            }

            var order = new Dictionary<ToolCallEntry, int>();
            foreach (var a in all)
                if (!order.ContainsKey(a)) order[a] = order.Count;

            foreach (var phase in Layers(groups, deps, components, Math.Max(1, maxObjectsPerPhase)))
                result.Add(Unit(groups, phase, order));
            return result;
        }

        // Objetos repartidos en fases: por capa de dependencia y sin superar el tope.
        private static IEnumerable<List<int>> Layers(IList<(string Type, string Name, List<ToolCallEntry> Actions)> groups,
            List<HashSet<int>> deps, List<List<int>> components, int max)
        {
            // Sumar un grupo a la fase de su usuario puede cerrar un ciclo: se vuelve a contraer.
            var componentOf = new int[groups.Count];
            for (int c = 0; c < components.Count; c++)
                foreach (var i in components[c]) componentOf[i] = c;
            var graph = components.Select((members, c) => new HashSet<int>(
                members.SelectMany(i => deps[i]).Select(d => componentOf[d]).Where(d => d != c))).ToList();
            var nodes = StronglyConnected(graph)
                .Select(merged => merged.SelectMany(c => components[c]).ToList()).ToList();

            var nodeOf = new int[groups.Count];
            for (int n = 0; n < nodes.Count; n++)
                foreach (var i in nodes[n]) nodeOf[i] = n;
            bool Leading(int n) => nodes[n].All(i => Rank(groups[i]) < 2);
            // StronglyConnected entrega cada nodo después de sus dependencias: basta una pasada.
            var layer = new int[nodes.Count];
            for (int n = 0; n < nodes.Count; n++)
            {
                layer[n] = 1;
                foreach (var d in nodes[n].SelectMany(i => deps[i]).Select(i => nodeOf[i]).Where(d => d != n))
                    layer[n] = Math.Max(layer[n], layer[d] + (Leading(d) ? 0 : 1));
            }

            foreach (var level in Enumerable.Range(0, nodes.Count).GroupBy(n => layer[n]).OrderBy(g => g.Key))
            {
                var phase = new List<int>();
                // Contenedores y dominios (en orden de dependencia) y después el resto en el orden del plan.
                foreach (var n in level.OrderBy(n => nodes[n].Min(i => Rank(groups[i])))
                    .ThenBy(n => Leading(n) ? n : nodes[n].Min()))
                {
                    if (phase.Count > 0 && phase.Count + nodes[n].Count > max)
                    {
                        yield return phase;
                        phase = new List<int>();
                    }
                    phase.AddRange(nodes[n].OrderBy(i => IsGroup(groups[i].Type))
                        .ThenBy(i => Rank(groups[i])).ThenBy(i => i));
                }
                yield return phase;
            }
        }

        // Orden dentro de una fase: contenedores, dominios y el resto.
        private static int Rank((string Type, string Name, List<ToolCallEntry> Actions) g)
            => CreatesContainer(g) ? 0 : string.Equals(g.Type, "Domain", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

        // Acciones de la fase: estructura, atributos que miran a otro miembro, código y, al final, las llamadas.
        private static PhaseUnit Unit(IList<(string Type, string Name, List<ToolCallEntry> Actions)> groups,
            List<int> phase, Dictionary<ToolCallEntry, int> order)
        {
            var unit = new PhaseUnit();
            var members = phase.Select(i => groups[i]).ToList();
            // Los grupos al final: el primer objeto da nombre a la fase.
            foreach (var m in members.OrderBy(m => IsGroup(m.Type)))
                unit.Objects.Add((m.Type, m.Name));

            var actions = members.SelectMany(m => m.Actions).ToList();
            var names = members.Where(m => CallOrdering.IsCallable(m.Type)).Select(m => m.Name).ToList();
            var tiers = members.Count(m => !IsGroup(m.Type)) > 1
                ? Tiers(members, names)
                : new Dictionary<ToolCallEntry, int>();
            var depths = CallOrdering.CallDepths(actions, names);
            int Tier(ToolCallEntry a) => tiers.TryGetValue(a, out var t) ? t : 0;

            var leading = new Dictionary<ToolCallEntry, (int Rank, int Position)>();
            for (int p = 0; p < members.Count; p++)
                if (Rank(members[p]) < 2)
                    foreach (var a in members[p].Actions) leading[a] = (Rank(members[p]), p);
            (int Rank, int Position) Place(ToolCallEntry a) => leading.TryGetValue(a, out var x) ? x : (2, 0);

            unit.Actions.AddRange(OrderGroupsBeforeUse(actions
                .OrderBy(Tier)
                .ThenBy(a => Tier(a) == 3 ? CallOrdering.Depth(depths, a) : 0)
                .ThenBy(a => Place(a).Rank).ThenBy(a => Place(a).Position)
                .ThenBy(a => order[a]).ToList()));
            return unit;
        }

        /// <summary>
        /// Adelanta create_subtype_group/add_subtype para que queden antes de la Transaction que usa sus
        /// subtipos (o, si el propio plan crea los supertipos en el medio, justo después de ellos). Nunca los atrasa.
        /// El código que llama a algo que la lista arma más adelante pasa al final (ver CallOrdering).
        /// </summary>
        public static List<ToolCallEntry> OrderGroupsBeforeUse(List<ToolCallEntry> actions)
        {
            if (actions == null) return null;
            var list = actions.ToList();
            foreach (var a in actions.Where(IsSubtypeAction).ToList())
            {
                var specs = SubtypesOf(a).ToList();
                var subtypes = new HashSet<string>(specs.Select(s => s.Subtype), StringComparer.OrdinalIgnoreCase);
                var supertypes = new HashSet<string>(specs.Where(s => s.Supertype != null).Select(s => s.Supertype),
                    StringComparer.OrdinalIgnoreCase);
                int firstUse = list.FindIndex(x => ActionTarget.AddedAttributeName(x) is string n && subtypes.Contains(n));
                if (firstUse < 0) continue;
                var trn = ActionTarget.NameOf(list[firstUse]);
                int insert = list.FindIndex(x => x != null && !IsSubtypeAction(x)
                    && string.Equals(ActionTarget.NameOf(x), trn, StringComparison.OrdinalIgnoreCase));
                var group = ActionTarget.NameOf(a);
                for (int i = insert; i < firstUse; i++)
                {
                    var x = list[i];
                    bool needed = Creates(x).Any(supertypes.Contains)
                        || (x != a && IsSubtypeAction(x) && ActionTarget.CreatesObject(x)
                            && string.Equals(ActionTarget.NameOf(x), group, StringComparison.OrdinalIgnoreCase));
                    if (needed) insert = i + 1;
                }
                int current = list.IndexOf(a);
                if (current <= insert) continue;
                list.RemoveAt(current);
                list.Insert(insert, a);
            }
            return CallOrdering.DeferCalls(list);
        }

        private static List<HashSet<int>> Dependencies(IList<(string Type, string Name, List<ToolCallEntry> Actions)> groups)
        {
            var autoKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var adders = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            var subtypeGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < groups.Count; i++)
                foreach (var a in groups[i].Actions)
                {
                    if (ActionTarget.AutoKeyAttributeName(a) is string key) autoKey[key] = i;
                    if (ActionTarget.AddedAttributeName(a) is string added)
                    {
                        if (!adders.TryGetValue(added, out var list)) adders[added] = list = new List<int>();
                        list.Add(i);
                    }
                    if (IsSubtypeAction(a))
                        foreach (var s in SubtypesOf(a)) subtypeGroup[s.Subtype] = i;
                }

            // Dueño de un atributo: su grupo si es subtipo; quien lo crea como clave automática; si no, la
            // transacción cuyo nombre es su prefijo (convención de nombres) o la primera que lo agrega.
            int Owner(string name)
            {
                if (subtypeGroup.TryGetValue(name, out var g)) return g;
                if (autoKey.TryGetValue(name, out var k)) return k;
                if (!adders.TryGetValue(name, out var list)) return -1;
                var prefixed = list.Where(i => name.StartsWith(groups[i].Name, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(i => groups[i].Name.Length).ToList();
                return prefixed.Count > 0 ? prefixed[0] : list[0];
            }

            var containers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < groups.Count; i++)
                if (CreatesContainer(groups[i])) containers[groups[i].Name] = i;

            // Objetos del plan que el código puede llamar.
            var callable = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < groups.Count; i++)
                if (CallOrdering.IsCallable(groups[i].Type) && !callable.ContainsKey(groups[i].Name))
                    callable[groups[i].Name] = i;

            // Dominios y SDT del plan, para lo que se define a partir de ellos.
            var types = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < groups.Count; i++)
                if (IsDataType(groups[i].Type)) types[groups[i].Name] = i;

            var deps = new List<HashSet<int>>();
            for (int i = 0; i < groups.Count; i++)
            {
                var set = new HashSet<int>();
                foreach (var a in groups[i].Actions)
                {
                    // El destino (módulo/carpeta) que crea el plan va antes que lo que se ubica en él.
                    foreach (var segment in ContainerPath.Segments(ContainerPath.DestinationOf(a)))
                        if (containers.TryGetValue(segment, out var c) && c != i) set.Add(c);
                    var names = new List<string>();
                    if (ActionTarget.AddedAttributeName(a) is string added) names.Add(added);
                    // Variable o item basado en un atributo, dominio o SDT: eso tiene que existir antes.
                    if (ActionTarget.BasedOnAttributeName(a) is string basedOn) names.Add(basedOn);
                    foreach (var type in ActionTarget.BasedOnTypeNames(a))
                        if (types.TryGetValue(type, out var t) && t != i) set.Add(t);
                    if (IsSubtypeAction(a))
                        names.AddRange(SubtypesOf(a).Where(s => s.Supertype != null).Select(s => s.Supertype));
                    var code = CodeReferences.CodeOf(a);
                    foreach (var called in CodeReferences.Calls(code, callable.Keys, containers.Keys))
                        if (callable[called] != i) set.Add(callable[called]);
                    names.AddRange(CodeReferences.DataIdentifiers(code));
                    foreach (var n in names)
                    {
                        var owner = Owner(n);
                        if (owner >= 0 && owner != i) set.Add(owner);
                    }
                }
                deps.Add(set);
            }
            return deps;
        }

        // Tarjan: cada componente sale después de sus dependencias y se respeta el orden original.
        private static List<List<int>> StronglyConnected(List<HashSet<int>> deps)
        {
            var result = new List<List<int>>();
            var index = new int[deps.Count];
            var low = new int[deps.Count];
            var onStack = new bool[deps.Count];
            var stack = new Stack<int>();
            int counter = 1;

            void Visit(int v)
            {
                index[v] = low[v] = counter++;
                stack.Push(v);
                onStack[v] = true;
                foreach (var w in deps[v].OrderBy(x => x))
                {
                    if (index[w] == 0) { Visit(w); low[v] = Math.Min(low[v], low[w]); }
                    else if (onStack[w]) low[v] = Math.Min(low[v], index[w]);
                }
                if (low[v] != index[v]) return;
                var component = new List<int>();
                int n;
                do { n = stack.Pop(); onStack[n] = false; component.Add(n); } while (n != v);
                component.Sort();
                result.Add(component);
            }

            for (int i = 0; i < deps.Count; i++)
                if (index[i] == 0) Visit(i);
            return result;
        }

        // Usuarios de cada grupo, sumando los de los grupos cuyos supertipos son subtipos suyos.
        private static Dictionary<string, HashSet<string>> TransitiveGroupUsers(List<ToolCallEntry> actions)
        {
            var users = ActionTarget.SubtypeGroupUsersInPlan(actions);
            var groupOfSubtype = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var subtypeActions = actions.Where(IsSubtypeAction).ToList();
            foreach (var a in subtypeActions)
                foreach (var s in SubtypesOf(a)) groupOfSubtype[s.Subtype] = ActionTarget.NameOf(a);

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var a in subtypeActions)
                {
                    if (!users.TryGetValue(ActionTarget.NameOf(a) ?? "", out var own)) continue;
                    foreach (var s in SubtypesOf(a))
                    {
                        if (s.Supertype == null || !groupOfSubtype.TryGetValue(s.Supertype, out var parent) || parent == null) continue;
                        if (!users.TryGetValue(parent, out var set))
                            users[parent] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var u in own.ToList()) changed |= set.Add(u);
                    }
                }
            }
            return users;
        }

        // Nivel de cada acción tardía (las demás son 0): 1 = atributo sobre la clave automática de otro
        // miembro o variable sobre un atributo que arma otro miembro, 2 = código, 3 = código que llama a otro.
        private static Dictionary<ToolCallEntry, int> Tiers(
            List<(string Type, string Name, List<ToolCallEntry> Actions)> members, List<string> names)
        {
            var tiers = new Dictionary<ToolCallEntry, int>();
            var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in members)
                foreach (var a in m.Actions)
                    if (ActionTarget.AutoKeyAttributeName(a) is string key) keys[key] = m.Name;
            foreach (var m in members.Where(w => !IsGroup(w.Type)))
                foreach (var a in m.Actions)
                {
                    var based = ActionTarget.BasedOnAttributeName(a);
                    var used = ActionTarget.AddedAttributeName(a) ?? based;
                    if (CodeReferences.WritesCode(a))
                        tiers[a] = CallOrdering.CalledBy(a, names).Count > 0 ? 3 : 2;
                    else if (used != null && keys.TryGetValue(used, out var owner)
                             && !string.Equals(owner, m.Name, StringComparison.OrdinalIgnoreCase))
                        tiers[a] = 1;
                    else if (based != null && members.Any(o => o.Name != m.Name
                             && o.Actions.Any(x => string.Equals(ActionTarget.AddedAttributeName(x), based,
                                 StringComparison.OrdinalIgnoreCase))))
                        tiers[a] = 1;
                }
            return tiers;
        }

        private static bool CreatesContainer((string Type, string Name, List<ToolCallEntry> Actions) g)
            => (string.Equals(g.Type, "Module", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(g.Type, "Folder", StringComparison.OrdinalIgnoreCase))
               && g.Actions.Any(ActionTarget.CreatesObject);

        private static bool IsDataType(string type)
            => string.Equals(type, "Domain", StringComparison.OrdinalIgnoreCase)
               || string.Equals(type, "SDT", StringComparison.OrdinalIgnoreCase);

        private static bool IsGroup(string type)
            => string.Equals(type, ActionTarget.SubtypeGroupType, StringComparison.OrdinalIgnoreCase);

        private static bool IsSubtypeAction(ToolCallEntry a)
        {
            var tool = ToolNameNormalizer.Normalize(a?.Tool);
            return string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tool, "add_subtype", StringComparison.OrdinalIgnoreCase);
        }

        // Nombres de atributo que la acción hace existir.
        private static IEnumerable<string> Creates(ToolCallEntry a)
        {
            if (ActionTarget.AutoKeyAttributeName(a) is string key) yield return key;
            if (ActionTarget.AddedAttributeName(a) is string added) yield return added;
            if (IsSubtypeAction(a))
                foreach (var s in SubtypesOf(a)) yield return s.Subtype;
        }

        // Pares "Subtipo:Supertipo" de create_subtype_group, o el de add_subtype.
        private static IEnumerable<(string Subtype, string Supertype)> SubtypesOf(ToolCallEntry a)
        {
            string Read(string key)
                => a.Parameters != null && a.Parameters.TryGetValue(key, out var v) ? v?.ToString()?.Trim() : null;

            var single = Read("subtypeName");
            if (!string.IsNullOrEmpty(single))
            {
                yield return (single, Read("supertype"));
                yield break;
            }
            foreach (var spec in (Read("subtypes") ?? "").Split(','))
            {
                var parts = spec.Split(':');
                if (parts[0].Trim().Length > 0)
                    yield return (parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : null);
            }
        }
    }
}
