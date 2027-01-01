using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Objetos que el plan MODIFICA y que otro objeto del plan usa como tipo (Transaction como Business
    // Component, SDT): quien los usa tiene que enlazar con su temporal, que lleva los cambios del plan.
    public partial class DryRunEngine
    {
        private sealed class ModifiedProvider
        {
            public string Kind;
            public string KeyName;          // primera clave real (el temporal usa '{temporal}Id')
            public bool IsBusinessComponent;
            public JArray SdtItems;         // estructura real de un SDT, para sembrar su temporal
        }

        private sealed class ModifiedTypes
        {
            public readonly Dictionary<string, ModifiedProvider> Providers =
                new Dictionary<string, ModifiedProvider>(StringComparer.OrdinalIgnoreCase);
            // Grupo que consume → (variable, proveedor).
            public readonly Dictionary<string, List<(string Variable, string Provider)>> Uses =
                new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);

            public IEnumerable<string> ProvidersUsedBy(string group) => Uses.TryGetValue(group, out var u)
                ? u.Select(x => x.Provider).Distinct(StringComparer.OrdinalIgnoreCase)
                : Enumerable.Empty<string>();
        }

        private ModifiedTypes FindModifiedTypes(List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            SessionContext session)
        {
            var found = new ModifiedTypes();
            var candidates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var modified = simulated.Where(n => !groupActions[n].Any(IsCreate)).ToList();
            foreach (var name in modified)
            {
                var kind = groupTypes[name] ?? (groupTypes[name] = ResolveExistingObjectType(name, session));
                if (kind != null && StructuredKinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
                    candidates[name] = kind;
            }
            if (candidates.Count == 0) return found;

            var planTypes = candidates.ToDictionary(c => c.Key, c => new PlanType { Kind = c.Value, Existing = true },
                StringComparer.OrdinalIgnoreCase);
            var byVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in simulated)
            {
                var uses = new List<(string, string)>();
                // Variables que el objeto ya tiene.
                if (modified.Contains(group, StringComparer.OrdinalIgnoreCase))
                    foreach (var v in ReadData("get_variables_part", group, groupTypes[group], session)?["variables"] as JArray
                        ?? new JArray())
                    {
                        var typeName = v.Value<string>("typeName") ?? v.Value<string>("sdtName");
                        var provider = typeName?.Split(',')[0].Split('.')
                            .FirstOrDefault(s => candidates.ContainsKey(s.Trim()))?.Trim();
                        if (provider == null || string.Equals(provider, group, StringComparison.OrdinalIgnoreCase)) continue;
                        uses.Add((v.Value<string>("name"), provider));
                        byVariables.Add(provider);
                    }
                // Variables e items que agrega el plan.
                foreach (var a in groupActions[group].Where(x => !IsCreate(x)))
                    foreach (var key in TypeRefKeys)
                    {
                        var provider = PlanTypeName(GetParam(a, key.Key), GetParam(a, "sdtModule"), key.Value, planTypes, out _);
                        if (provider != null && !string.Equals(provider, group, StringComparison.OrdinalIgnoreCase))
                            uses.Add((GetParam(a, "variableName"), provider));
                    }
                if (uses.Count > 0) found.Uses[group] = uses;
            }

            foreach (var name in found.Uses.Values.SelectMany(u => u.Select(x => x.Item2))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                var provider = new ModifiedProvider { Kind = candidates[name] };
                if (IsTransactionType(provider.Kind))
                {
                    var attrs = ReadData("get_transaction_attributes", name, provider.Kind, session,
                        ("levelIndex", 0), ("fromStructure", true))?["attributes"] as JArray;
                    provider.KeyName = attrs?.FirstOrDefault(a => a.Value<bool?>("isPrimaryKey") == true)?.Value<string>("name");
                    provider.IsBusinessComponent = byVariables.Contains(name)
                        || groupActions[name].Any(IsBusinessComponentChange)
                        || (ReadData("get_object_properties", name, provider.Kind, session)?["allProperties"] as JArray)?
                            .Any(p => string.Equals((string)p["name"], "BusinessComponent", StringComparison.OrdinalIgnoreCase)
                                && string.Equals(p["value"]?.ToString(), "True", StringComparison.OrdinalIgnoreCase)) == true;
                }
                else
                {
                    provider.SdtItems = ReadData("get_sdt_structure", name, provider.Kind, session)?["items"] as JArray;
                    if (provider.SdtItems == null || !provider.SdtItems.All(CanCopySdtItem))
                    {
                        Log.Warn($"[DryRun] SDT '{name}' con subniveles o tipos que no se pueden copiar: se sigue usando el real.");
                        continue;
                    }
                }
                found.Providers[name] = provider;
            }
            foreach (var uses in found.Uses.Values) uses.RemoveAll(u => !found.Providers.ContainsKey(u.Provider));
            return found;
        }

        private JObject ReadData(string tool, string objName, string objType, SessionContext session,
            params (string Key, object Value)[] extra)
        {
            try
            {
                var pars = new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType } };
                foreach (var e in extra) pars[e.Key] = e.Value;
                var r = _tools.Invoke(tool, pars, session);
                return r?.Success == true && r.Data != null ? JObject.FromObject(r.Data) : null;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] {tool}('{objName}'): {ex.Message}");
                return null;
            }
        }

        private static bool IsBusinessComponentChange(ToolCallEntry a)
            => string.Equals(ToolNameNormalizer.Normalize(a.Tool), "update_object_property", StringComparison.OrdinalIgnoreCase)
               && string.Equals(GetParam(a, "propertyName"), "BusinessComponent", StringComparison.OrdinalIgnoreCase);

        private static string PrimitiveName(string type)
            => PrimitiveTypes.FirstOrDefault(p => string.Equals(p, type, StringComparison.OrdinalIgnoreCase));

        private static bool CanCopySdtItem(JToken item)
            => item["items"] == null
               && (!string.IsNullOrWhiteSpace((string)item["basedOnDomain"]) || PrimitiveName((string)item["type"]) != null);

        private void SeedSdtItems(string tempName, JArray items, SessionContext session)
        {
            foreach (var item in items)
            {
                var name = (string)item["name"];
                var pars = new Dictionary<string, object>
                {
                    { "objectName", tempName }, { "objectType", "SDT" }, { "itemName", name },
                    { "isCollection", item.Value<bool?>("isCollection") == true },
                    { "description", "item existente copiado para validación" }
                };
                var domain = (string)item["basedOnDomain"];
                if (!string.IsNullOrWhiteSpace(domain)) pars["basedOnDomain"] = domain;
                else pars["dataType"] = PrimitiveName((string)item["type"]);
                var r = _tools.Invoke("add_sdt_item", pars, session);
                if (!r.Success) Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar el item '{name}': {r.Error}");
            }
        }

        // Nombres reales → temporales que copy_variables tiene que enlazar en las variables de 'group'.
        private static Dictionary<string, string> VariableTypeMap(ModifiedTypes types, string group,
            Dictionary<string, string> objectRenameMap)
        {
            var map = types.ProvidersUsedBy(group).Where(objectRenameMap.ContainsKey)
                .ToDictionary(p => p, p => objectRenameMap[p], StringComparer.OrdinalIgnoreCase);
            return map.Count == 0 ? null : map;
        }

        private void ActivateBusinessComponent(ModifiedProvider provider, string tempName, SessionContext session)
        {
            if (!provider.IsBusinessComponent) return;
            var r = _tools.Invoke("update_object_property", new Dictionary<string, object>
            {
                { "objectName", tempName }, { "objectType", provider.Kind },
                { "propertyName", "BusinessComponent" }, { "propertyValue", "true" }
            }, session);
            if (!r.Success) Log.Warn($"[DryRun] '{tempName}': no se pudo activar Business Component: {r.Error}");
        }

        // '&Var.ClaveReal' → '&Var.{temporal}Id': el temporal no tiene la clave con su nombre real.
        private static void RemapModifiedKeys(Dictionary<string, object> pars, ModifiedTypes types, string group,
            Dictionary<string, string> objectRenameMap)
        {
            if (!types.Uses.TryGetValue(group, out var uses)) return;
            foreach (var key in CodeBearingParamKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string code) || string.IsNullOrEmpty(code)) continue;
                foreach (var use in uses)
                {
                    var keyName = types.Providers[use.Provider].KeyName;
                    if (keyName == null || use.Variable == null || !objectRenameMap.TryGetValue(use.Provider, out var temp))
                        continue;
                    code = Regex.Replace(code, $@"(?<=(?:&|&amp;){Regex.Escape(use.Variable)}\.){Regex.Escape(keyName)}\b",
                        temp + "Id", RegexOptions.IgnoreCase);
                }
                pars[key] = code;
            }
        }

        // El grupo define el 'parm' de su objeto: su código va antes que el de quienes lo llaman.
        private static bool ChangesParm(IEnumerable<ToolCallEntry> group, string objType)
            => !IsTransactionType(objType) && group.Any(a => Regex.IsMatch(
                (GetParam(a, "rule") ?? (string.Equals(GetParam(a, "partName"), "RulesPart", StringComparison.OrdinalIgnoreCase)
                    ? GetParam(a, "content") : null)) ?? string.Empty,
                @"\bparm\s*\(", RegexOptions.IgnoreCase));
    }
}
