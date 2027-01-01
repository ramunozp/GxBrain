using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Tipos (SDT, BC, dominio) que el mismo plan crea: en el DryRun existen con nombre temporal y en la raíz.
    public partial class DryRunEngine
    {
        private sealed class PlanType
        {
            public string Kind;   // objectType del create_object
            public string Module; // módulo real pedido por el plan; el temporal se crea en la raíz
            public bool Existing;  // modificado (no creado) por el plan: su módulo no se conoce
        }

        private static readonly string[] StructuredKinds = { "SDT", "Transaction", "BC" };

        // Parámetros cuyo valor nombra un tipo, con las clases de objeto que admite cada uno.
        private static readonly Dictionary<string, string[]> TypeRefKeys = new Dictionary<string, string[]>
        {
            { "sdtName", StructuredKinds },
            { "basedOnSdt", StructuredKinds },
            { "basedOnDomain", new[] { "Domain" } },
            { "dataType", new[] { "SDT", "Transaction", "BC", "Domain" } },
        };

        private static Dictionary<string, PlanType> PlanTypes(IEnumerable<ToolCallEntry> plan)
        {
            var types = new Dictionary<string, PlanType>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in plan.Where(IsCreate))
            {
                var name = GetParam(a, "objectName");
                var kind = GetParam(a, "objectType");
                if (!string.IsNullOrWhiteSpace(name) && TypeRefKeys["dataType"].Contains(kind, StringComparer.OrdinalIgnoreCase))
                    types[name] = new PlanType { Kind = kind, Module = GetParam(a, "module") };
            }
            return types;
        }

        // Nombre del tipo del plan al que apunta el valor ('Nombre', 'Nombre.Item' o 'Modulo.Nombre'); null si
        // no es uno del plan. 'item' es el sub-tipo que hay que conservar.
        private static string PlanTypeName(string value, string module, string[] kinds,
            Dictionary<string, PlanType> types, out string item)
        {
            item = string.Empty;
            if (string.IsNullOrWhiteSpace(value) || PrimitiveTypes.Contains(value)) return null;

            bool Matches(string name, string requiredModule) => types.TryGetValue(name, out var t)
                && kinds.Contains(t.Kind, StringComparer.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(requiredModule) || t.Existing
                    || string.Equals(requiredModule, t.Module, StringComparison.OrdinalIgnoreCase));

            if (Matches(value, module)) return value;
            int first = value.IndexOf('.');
            if (first < 0) return null;
            var head = value.Substring(0, first);
            if (Matches(head, module))
            {
                item = value.Substring(first);
                return head;
            }
            int last = value.LastIndexOf('.');
            var tail = value.Substring(last + 1);
            return Matches(tail, value.Substring(0, last)) ? tail : null;
        }

        // 'original': parámetros tal como vinieron en el plan; 'pars': la copia que va al temporal.
        private static void RemapTypeReferences(Dictionary<string, object> original, Dictionary<string, object> pars,
            Dictionary<string, PlanType> types, Dictionary<string, string> objectRenameMap)
        {
            if (original == null) return;
            foreach (var key in TypeRefKeys)
            {
                if (!original.TryGetValue(key.Key, out var v) || v == null) continue;
                string module = null;
                if (key.Key != "basedOnDomain" && original.TryGetValue("sdtModule", out var m)) module = m?.ToString();
                var name = PlanTypeName(v.ToString(), module, key.Value, types, out var item);
                if (name == null || !objectRenameMap.TryGetValue(name, out var temp)) continue;
                pars[key.Key] = temp + item;
                if (key.Key != "basedOnDomain") pars.Remove("sdtModule");
            }
        }

        // BusinessComponent de un objeto nuevo va con la metadata: otro objeto del plan lo usa como tipo.
        private static bool IsNewBusinessComponent(ToolCallEntry a, IEnumerable<ToolCallEntry> group)
            => string.Equals(ToolNameNormalizer.Normalize(a.Tool), "update_object_property", StringComparison.OrdinalIgnoreCase)
               && string.Equals(GetParam(a, "propertyName"), "BusinessComponent", StringComparison.OrdinalIgnoreCase)
               && group.Any(IsCreate);

        private static bool IsCreate(ToolCallEntry a)
            => string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<string> TypeProviders(IEnumerable<ToolCallEntry> group, Dictionary<string, PlanType> types)
        {
            foreach (var a in group)
            {
                // El destino de menú o URL Rewrite tiene que existir antes que quien apunta a él.
                var target = GetParam(a, "targetObject");
                if (!string.IsNullOrWhiteSpace(target)) yield return target.Split('.').Last().Trim();

                foreach (var key in TypeRefKeys)
                {
                    string module = key.Key == "basedOnDomain" ? null : GetParam(a, "sdtModule");
                    // El dataType de create_object describe al propio dominio.
                    if (IsCreate(a)) continue;
                    var name = PlanTypeName(GetParam(a, key.Key), module, key.Value, types, out _);
                    if (name != null) yield return name;
                }
            }
        }

        // Cada tipo se crea antes que quien lo usa. 'rebuild' suma los proveedores de lo que se vuelve a
        // construir: un resultado reusado no deja temporal al que enlazar.
        private static List<string> OrderByTypeProviders(List<string> names,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, PlanType> types,
            DryRunResult previousResult, HashSet<string> rebuild, ModifiedTypes modified)
        {
            var actual = names.ToDictionary(n => n, n => n, StringComparer.OrdinalIgnoreCase);
            var ordered = new List<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string name)
            {
                if (!visited.Add(name)) return; // una referencia circular conserva el orden del plan
                foreach (var provider in TypeProviders(groupActions[name], types).Concat(modified.ProvidersUsedBy(name)))
                    if (actual.TryGetValue(provider, out var group)) Visit(group);
                ordered.Add(name);
            }
            names.ForEach(Visit);

            for (int i = ordered.Count - 1; i >= 0; i--)
            {
                var name = ordered[i];
                if (!rebuild.Contains(name) && previousResult != null
                    && previousResult.GroupActionsHash.TryGetValue(name, out var hash)
                    && hash == ComputeGroupHash(groupActions[name]))
                    continue;
                foreach (var provider in TypeProviders(groupActions[name], types).Concat(modified.ProvidersUsedBy(name)))
                    if (actual.TryGetValue(provider, out var group)) rebuild.Add(group);
            }
            return ordered;
        }
    }
}
