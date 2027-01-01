using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // SubType Groups del plan como temporales: sin ellos, una Transaction que usa un subtipo del mismo plan
    // fallaba con "Atributo global no encontrado". Cada grupo se crea con subtipos temporales apenas sus
    // supertipos existen en el sandbox; las acciones que usan un subtipo todavía inexistente se difieren
    // (cubre también el grupo cuyo supertipo lo crea la misma transacción que usa el subtipo).
    public partial class DryRunEngine
    {
        private const string CreateGroupTool = "create_subtype_group";
        private const string AddSubtypeToolName = "add_subtype";

        // Claves cuyo valor completo es el nombre de un atributo que ya tiene que existir.
        private static readonly string[] SubtypeUseKeys =
            { "attributeName", "keyAttributeName", "basedOnAttribute", "definedByAttribute" };

        private sealed class SubtypeSpecRef
        {
            public string Name;
            public string Supertype;
        }

        private sealed class SubtypeTempGroup
        {
            public string Name;
            public string Description;
            public string TempName;
            public readonly List<SubtypeSpecRef> Specs = new List<SubtypeSpecRef>();
            public readonly List<ToolCallEntry> Actions = new List<ToolCallEntry>();
            public bool Attempted;
            public bool Created;
        }

        private sealed class SubtypeTempPlan
        {
            public readonly List<SubtypeTempGroup> Groups = new List<SubtypeTempGroup>();
            // Atributos que el plan crea (incluidos los subtipos) y todavía no existen en el sandbox.
            public readonly HashSet<string> Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            private IEnumerable<SubtypeSpecRef> Specs => Groups.SelectMany(g => g.Specs);

            public bool Handles(ToolCallEntry a) => Groups.Any(g => g.Actions.Contains(a));

            public bool IsReferencedBy(IEnumerable<ToolCallEntry> actions) => Mentions(actions, Specs.Select(s => s.Name));

            public bool UsesFailedGroup(IEnumerable<ToolCallEntry> actions) =>
                Mentions(actions, Groups.Where(g => g.Attempted && !g.Created).SelectMany(g => g.Specs).Select(s => s.Name));

            public bool Needs(ToolCallEntry a) => SubtypeUseKeys.Any(key =>
                a?.Parameters != null && a.Parameters.TryGetValue(key, out var v) && v != null
                && Pending.Contains(v.ToString()) && Specs.Any(s => string.Equals(s.Name, v.ToString(), StringComparison.OrdinalIgnoreCase)));

            private bool Mentions(IEnumerable<ToolCallEntry> actions, IEnumerable<string> names)
            {
                var list = names.ToList();
                if (list.Count == 0) return false;
                var pattern = new Regex(@"\b(" + string.Join("|", list.Select(Regex.Escape)) + @")\b", RegexOptions.IgnoreCase);
                return actions.Where(a => a?.Parameters != null && !Handles(a))
                    .Any(a => a.Parameters.Values.Any(v => v != null && pattern.IsMatch(v.ToString())));
            }
        }

        // Subtipos que declara una acción (create_subtype_group o add_subtype); vacío en cualquier otra.
        private static List<SubtypeSpecRef> PlannedSubtypes(ToolCallEntry a)
        {
            var specs = new List<SubtypeSpecRef>();
            var tool = ToolNameNormalizer.Normalize(a?.Tool);
            if (string.Equals(tool, AddSubtypeToolName, StringComparison.OrdinalIgnoreCase))
                specs.Add(new SubtypeSpecRef { Name = GetParam(a, "subtypeName")?.Trim(), Supertype = GetParam(a, "supertype")?.Trim() });
            else if (string.Equals(tool, CreateGroupTool, StringComparison.OrdinalIgnoreCase))
            {
                var raw = GetParam(a, "subtypes")?.Trim() ?? string.Empty;
                IEnumerable<string> items = null;
                if (raw.StartsWith("["))
                {
                    try
                    {
                        items = JArray.Parse(raw).Select(t => t.Type == JTokenType.Object
                            ? $"{t["name"] ?? t["subtypeName"]}:{t["supertype"] ?? t["superType"] ?? t["baseType"]}"
                            : t.ToString()).ToList();
                    }
                    catch (Exception ex) { Log.Warn($"[DryRun] 'subtypes' no es un JSON legible: {ex.Message}"); }
                }
                items = items ?? raw.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var item in items)
                {
                    var colon = item.IndexOf(':');
                    if (colon <= 0) continue;
                    specs.Add(new SubtypeSpecRef { Name = item.Substring(0, colon).Trim(), Supertype = item.Substring(colon + 1).Trim() });
                }
            }
            specs.RemoveAll(s => string.IsNullOrWhiteSpace(s.Name) || string.IsNullOrWhiteSpace(s.Supertype));
            return specs;
        }

        // null cuando ninguna otra acción usa un subtipo del plan: esos grupos se validan solo por formato.
        private SubtypeTempPlan BuildSubtypeTempPlan(List<ToolCallEntry> actions)
        {
            var plan = new SubtypeTempPlan();
            foreach (var a in actions)
            {
                var specs = PlannedSubtypes(a);
                var name = GetParam(a, "groupName")?.Trim();
                if (specs.Count == 0 || string.IsNullOrWhiteSpace(name)) continue;
                var group = plan.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
                if (group == null)
                    plan.Groups.Add(group = new SubtypeTempGroup { Name = name, TempName = TempObjectName(name, ActionTarget.SubtypeGroupType) });
                group.Description = group.Description ?? GetParam(a, "description");
                group.Specs.AddRange(specs);
                group.Actions.Add(a);
            }
            return plan.IsReferencedBy(actions) ? plan : null;
        }

        private void PrepareSubtypeTemps(SubtypeTempPlan plan, IEnumerable<ToolCallEntry> simulatedActions,
            Dictionary<string, string> attrRenameMap)
        {
            if (plan == null) return;
            foreach (var spec in plan.Groups.SelectMany(g => g.Specs))
            {
                attrRenameMap[spec.Name] = TempAttrName(spec.Name);
                plan.Pending.Add(spec.Name);
            }
            plan.Pending.UnionWith(ProvidedAttributes(simulatedActions));
        }

        // Atributos que las acciones hacen existir (no las referencias a atributos existentes).
        private static IEnumerable<string> ProvidedAttributes(IEnumerable<ToolCallEntry> actions)
        {
            foreach (var a in actions)
            {
                var key = ActionTarget.AutoKeyAttributeName(a);
                if (key != null) yield return key;
                var added = ActionTarget.AddedAttributeName(a);
                if (added != null && (!string.IsNullOrWhiteSpace(GetParam(a, "dataType"))
                    || string.Equals(ToolNameNormalizer.Normalize(a.Tool), "add_transaction_level", StringComparison.OrdinalIgnoreCase)))
                    yield return added;
            }
        }

        private static void MarkProvidedAttributes(SubtypeTempPlan plan, IEnumerable<ToolCallEntry> applied)
        {
            if (plan == null) return;
            var subtypeNames = new HashSet<string>(plan.Groups.SelectMany(g => g.Specs).Select(s => s.Name),
                StringComparer.OrdinalIgnoreCase);
            foreach (var name in ProvidedAttributes(applied.Where(a => a != null)))
                if (!subtypeNames.Contains(name)) plan.Pending.Remove(name);
        }

        // Aparta, desde la primera acción que usa un subtipo sin crear, el resto del grupo (conserva el orden).
        private static void DeferSubtypeActions(SubtypeTempPlan plan, GroupDryRunState state,
            List<ToolCallEntry> originals, List<ToolCallEntry> prepared, int first)
        {
            if (plan == null) return;
            for (int i = first; i < prepared.Count; i++)
            {
                if (!plan.Needs(originals[i])) continue;
                state.Deferred = prepared.GetRange(i, prepared.Count - i);
                state.DeferredOriginals = originals.GetRange(i, originals.Count - i);
                prepared.RemoveRange(i, prepared.Count - i);
                return;
            }
        }

        // 'force': ya no queda nada por crear; el grupo se intenta aunque falte un supertipo y la tool dice por qué.
        private bool CreateReadySubtypeGroups(SubtypeTempPlan plan, bool force, DryRunResult result,
            Dictionary<string, string> attrRenameMap, SessionContext session, CancellationToken cancellationToken)
        {
            if (plan == null) return false;
            bool any = false;
            bool progressed = true;
            while (progressed)
            {
                progressed = false;
                foreach (var group in plan.Groups.Where(g => !g.Attempted))
                {
                    var own = new HashSet<string>(group.Specs.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
                    if (!force && group.Specs.Any(s => !own.Contains(s.Supertype) && plan.Pending.Contains(s.Supertype))) continue;
                    cancellationToken.ThrowIfCancellationRequested();
                    CreateSubtypeTempGroup(plan, group, result, attrRenameMap, session);
                    progressed = any = true;
                }
            }
            return any;
        }

        private void CreateSubtypeTempGroup(SubtypeTempPlan plan, SubtypeTempGroup group, DryRunResult result,
            Dictionary<string, string> attrRenameMap, SessionContext session)
        {
            Monitor.Enter(GetTempLock(group.TempName));
            group.Attempted = true; // desde aquí ReleaseSubtypeLocks libera el lock

            // Residuos de una corrida anterior: el grupo primero, después sus subtipos.
            DeleteResidual(group.TempName, ActionTarget.SubtypeGroupType, session);
            foreach (var spec in Enumerable.Reverse(group.Specs))
                DeleteResidual(attrRenameMap[spec.Name], ActionTarget.AttributeType, session);

            string error;
            try
            {
                var subtypes = group.Specs.Select(s =>
                    attrRenameMap[s.Name] + ":" + (attrRenameMap.TryGetValue(s.Supertype, out var t) ? t : s.Supertype));
                var r = _tools.Invoke(CreateGroupTool, new Dictionary<string, object>
                {
                    { "groupName", group.TempName },
                    { "description", group.Description ?? $"Grupo para {group.Name}" },
                    { "subtypes", string.Join(", ", subtypes) }
                }, session);
                error = r.Success ? null : r.Error ?? "sin detalle";
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción creando el grupo temporal de '{group.Name}': {ex.Message}");
                error = ex.Message;
            }

            if (error == null)
            {
                group.Created = true;
                foreach (var spec in group.Specs) plan.Pending.Remove(spec.Name);
                return;
            }

            // Nombres temporales → reales, del más largo al más corto para no recortar uno dentro de otro.
            var names = attrRenameMap.Select(kv => (Temp: kv.Value, Real: kv.Key))
                .Concat(new[] { (Temp: group.TempName, Real: group.Name) })
                .OrderByDescending(n => n.Temp.Length);
            foreach (var n in names) error = SanitizeTempName(error, n.Temp, n.Real);
            var message = $"{ActionTarget.SubtypeGroupType}:{group.Name}: {error}";
            result.Errores.Add(message);
            if (!result.GroupErrors.TryGetValue(group.Name, out var errors))
                result.GroupErrors[group.Name] = errors = new List<string>();
            errors.Add(message);
        }

        // Fin de la Pasada 1: crea los grupos que faltan y aplica las acciones diferidas.
        private void CompleteSubtypeTemps(SubtypeTempPlan plan, List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, GroupDryRunState> groupStates,
            DryRunResult result, Dictionary<string, string> attrRenameMap, SessionContext session,
            CancellationToken cancellationToken)
        {
            if (plan == null) return;
            bool progressed = true;
            bool force = false;
            while (progressed || !force)
            {
                if (!progressed) force = true;
                progressed = CreateReadySubtypeGroups(plan, force, result, attrRenameMap, session, cancellationToken);
                foreach (var objName in simulated)
                {
                    if (!groupStates.TryGetValue(objName, out var state) || state.Deferred == null || !state.Created) continue;
                    if (plan.UsesFailedGroup(state.DeferredOriginals) || state.DeferredOriginals.Any(plan.Needs)) continue;
                    var deferred = state.Deferred;
                    state.Deferred = null;
                    ApplyDeferredActions(deferred, state, objName, result, session, cancellationToken);
                    MarkProvidedAttributes(plan, state.DeferredOriginals);
                    progressed = true;
                }
            }

            // Lo que depende de un grupo que no se pudo crear no se valida: solo daría errores derivados.
            foreach (var objName in simulated)
                if (groupStates.TryGetValue(objName, out var state)
                    && (state.Deferred != null || plan.UsesFailedGroup(groupActions[objName])))
                    state.SkipPassB = true;
        }

        private void ApplyDeferredActions(List<ToolCallEntry> deferred, GroupDryRunState state, string objName,
            DryRunResult result, SessionContext session, CancellationToken cancellationToken)
        {
            try
            {
                ApplyMetadataActions(deferred, 0, 0, state, objName, result, session, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción aplicando acciones diferidas de '{objName}': {ex.Message}");
                result.Errores.Add($"DryRun '{objName}': {SanitizeTempName(ex.Message, state.TempName, objName)}");
                state.SkipPassB = true;
            }
        }

        // Borra los grupos temporales y sus subtipos. Devuelve los subtipos temporales ya tratados.
        private HashSet<string> DeleteSubtypeTemps(SubtypeTempPlan plan, SessionContext session)
        {
            var attrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (plan == null) return attrs;
            foreach (var group in plan.Groups.Where(g => g.Attempted).Reverse())
            {
                if (group.Created && !TryDeleteTempObject(group.TempName, ActionTarget.SubtypeGroupType, session))
                    Log.Warn($"[DryRun] No se pudo borrar el grupo temporal '{group.TempName}'.");
                attrs.UnionWith(group.Specs.Select(s => TempAttrName(s.Name)));
            }
            DeleteTempAttributes(attrs.Reverse().ToList(), new HashSet<string>(), session);
            return attrs;
        }

        private void ReleaseSubtypeLocks(SubtypeTempPlan plan)
        {
            if (plan == null) return;
            foreach (var group in plan.Groups.Where(g => g.Attempted))
                Monitor.Exit(GetTempLock(group.TempName));
        }

        private void DeleteResidual(string name, string type, SessionContext session)
        {
            try
            {
                _tools.Invoke("delete_object", new Dictionary<string, object>
                {
                    { "objectName", name },
                    { "objectType", type },
                    { "confirm", true },
                    { "skipRecycleBin", true }
                }, session);
            }
            catch (Exception ex) { Log.Warn($"[DryRun] No se pudo borrar el residuo '{name}' ({type}): {ex.Message}"); }
        }
    }
}
