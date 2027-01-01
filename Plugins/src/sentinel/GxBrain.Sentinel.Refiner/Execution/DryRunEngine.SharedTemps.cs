using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Fase en memoria cuando el plan tiene subtipos o claves compartidas entre Transactions: se graban como
    // temporales SOLO los atributos compartidos y los grupos de subtipos, las Transactions se validan en
    // memoria contra ellos y todo se borra antes de seguir. Lo que no resulte concluyente va al camino con
    // temporales, junto con los objetos que le proveen atributos.
    public partial class DryRunEngine
    {
        private const string SharedAttributesLock = "shared-temp-attributes";

        // Lo que está grabado como temporal mientras se valida en memoria.
        private sealed class SharedTemps
        {
            public SubtypeTempPlan Subtypes;
            // Nombre real → temporal.
            public readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Resolvable;
        }

        private sealed class InMemoryPhase
        {
            public List<string> Remaining;
            // Plan de subtipos que necesita el camino con temporales (null si ninguno).
            public SubtypeTempPlan Subtypes;
            // Acciones de grupos ya validadas aquí.
            public readonly HashSet<ToolCallEntry> Handled = new HashSet<ToolCallEntry>();
            // Proveedores que hay que reconstruir aunque no hayan cambiado.
            public readonly HashSet<string> Rebuild = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private InMemoryPhase RunInMemoryPhase(List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            List<ToolCallEntry> plan, SubtypeTempPlan subtypes, DryRunResult result, DryRunResult previousResult,
            SessionContext session, CancellationToken cancellationToken, ModifiedTypes modified)
        {
            var phase = new InMemoryPhase { Remaining = simulated, Subtypes = subtypes };
            var reused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var providers = AttributeProviders(simulated, groupActions);
            var specs = SharedSpecs(simulated, groupActions, groupTypes, subtypes, providers, out var resolvable);

            // Sin temporales compartidos: cada grupo se decide por sí solo.
            Func<InMemoryPhase> isolated = () =>
            {
                phase.Remaining = ValidateInMemoryGroups(simulated, groupActions, groupTypes, plan, result,
                    previousResult, null, reused, session, cancellationToken, modified);
                return phase;
            };
            if (subtypes == null && specs.Count == 0) return isolated();

            var blocker = SharedTempsBlocker(subtypes, providers, specs);
            if (blocker != null)
            {
                Log.Info($"[Perf] dryrun modo=temporal motivo={blocker}");
                return subtypes == null ? isolated() : phase;
            }

            var shared = new SharedTemps { Subtypes = subtypes, Resolvable = resolvable };
            var watch = Stopwatch.StartNew();
            Monitor.Enter(GetTempLock(SharedAttributesLock));
            try
            {
                if (!CreateSharedAttributes(specs, shared, session))
                {
                    Log.Info("[Perf] dryrun modo=temporal motivo=fallo-atributos-temporales");
                    // Con subtipos nada es validable sin sus supertipos; sin ellos, los grupos aislados sí.
                    if (subtypes != null) return phase;
                    DeleteTempAttributes(specs.Select(s => s.TempName).ToList(), new HashSet<string>(), session);
                    return isolated();
                }
                if (subtypes != null) CreateSharedGroups(shared, result, session, cancellationToken);
                Log.Info($"[Perf] dryrun temporales-compartidos atributos={shared.Names.Count} ms={watch.ElapsedMilliseconds}");

                phase.Remaining = ValidateInMemoryGroups(simulated, groupActions, groupTypes, plan, result,
                    previousResult, shared, reused, session, cancellationToken, modified);
            }
            finally
            {
                try
                {
                    // Primero los grupos y sus subtipos, después los atributos que les sirven de supertipo.
                    DeleteSubtypeTemps(subtypes, session);
                    DeleteTempAttributes(specs.Select(s => s.TempName).ToList(), new HashSet<string>(), session);
                }
                catch (Exception ex) { Log.Error("[DryRun] Falló la limpieza de los temporales compartidos.", ex); }
                finally
                {
                    ReleaseSubtypeLocks(subtypes);
                    Monitor.Exit(GetTempLock(SharedAttributesLock));
                }
            }

            var failed = new HashSet<string>(
                subtypes?.Groups.Where(g => g.Attempted && !g.Created).Select(g => g.Name) ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            if (subtypes != null)
                phase.Handled.UnionWith(subtypes.Groups.SelectMany(g => g.Actions));
            phase.Subtypes = FallbackSubtypes(plan, groupActions, phase.Remaining, reused, failed);
            AddProviders(phase, groupActions, providers, reused);
            // El orden original importa para las dependencias entre temporales.
            var keep = new HashSet<string>(phase.Remaining, StringComparer.OrdinalIgnoreCase);
            phase.Remaining = simulated.Where(keep.Contains).ToList();
            return phase;
        }

        // Atributo que crea el plan → objeto que lo crea.
        private static Dictionary<string, string> AttributeProviders(List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions)
        {
            var providers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var objName in simulated)
                foreach (var name in ProvidedAttributes(groupActions[objName]))
                    if (!providers.ContainsKey(name)) providers[name] = objName;
            return providers;
        }

        // Atributos a grabar antes de validar: supertipos que crea el plan y claves o atributos de una
        // Transaction nueva que otra Transaction nueva referencia.
        private List<TemporaryAttributeSpec> SharedSpecs(List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            SubtypeTempPlan subtypes, Dictionary<string, string> providers, out HashSet<string> resolvable)
        {
            var newTransactions = simulated.Where(n => IsTransactionType(groupTypes[n])
                && groupActions[n].Any(ActionTarget.CreatesObject)).ToList();
            var others = simulated.Except(newTransactions).SelectMany(n => InMemoryEligibility.References(groupActions[n]));

            resolvable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var objName in newTransactions)
                foreach (var a in groupActions[objName])
                {
                    var key = ActionTarget.AutoKeyAttributeName(a);
                    if (key != null) resolvable.Add(key);
                    var added = ActionTarget.AddedAttributeName(a);
                    if (added != null && !string.IsNullOrWhiteSpace(GetParam(a, "dataType"))) resolvable.Add(added);
                }
            resolvable.ExceptWith(others);
            resolvable.ExceptWith(simulated);

            var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var objName in newTransactions)
                foreach (var name in InMemoryEligibility.References(groupActions[objName]))
                    if (resolvable.Contains(name) && providers.TryGetValue(name, out var owner)
                        && !string.Equals(owner, objName, StringComparison.OrdinalIgnoreCase))
                        needed.Add(name);
            foreach (var s in subtypes?.Groups.SelectMany(g => g.Specs) ?? Enumerable.Empty<SubtypeSpecRef>())
                if (providers.ContainsKey(s.Supertype)) needed.Add(s.Supertype);

            return needed.Select(n => SharedSpec(n, groupActions[providers[n]])).ToList();
        }

        private TemporaryAttributeSpec SharedSpec(string name, List<ToolCallEntry> group)
        {
            var spec = new TemporaryAttributeSpec { Name = name, TempName = TempAttrName(name) };
            foreach (var a in group)
            {
                if (string.Equals(ActionTarget.AutoKeyAttributeName(a), name, StringComparison.OrdinalIgnoreCase))
                {
                    spec.IsKey = true;
                    spec.Description = "Identificador de " + ActionTarget.NameOf(a);
                }
                if (!string.Equals(ActionTarget.AddedAttributeName(a), name, StringComparison.OrdinalIgnoreCase)) continue;
                spec.DataType = GetParam(a, "dataType") ?? spec.DataType;
                spec.Description = GetParam(a, "description") ?? spec.Description;
                if (int.TryParse(GetParam(a, "length"), out var length)) spec.Length = length;
                if (int.TryParse(GetParam(a, "decimals"), out var decimals)) spec.Decimals = decimals;
                if (bool.TryParse(GetParam(a, "autonumber"), out var autonumber)) spec.Autonumber = autonumber;
                if (bool.TryParse(GetParam(a, "isPrimaryKey"), out var isKey)) spec.IsKey = isKey;
            }
            return spec;
        }

        // null = se pueden grabar los temporales compartidos.
        private string SharedTempsBlocker(SubtypeTempPlan subtypes, Dictionary<string, string> providers,
            List<TemporaryAttributeSpec> specs)
        {
            if (_tools.GetTool(DryRunSupport.ValidateInMemory) == null) return "tool-no-disponible";
            if (specs.Count > 0 && _tools.GetTool(DryRunSupport.CreateTempAttributes) == null) return "tool-no-disponible";
            // Un supertipo que el plan crea de una forma que no se graba suelto (ej. clave de un nivel).
            var ready = new HashSet<string>(specs.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
            var orphan = subtypes?.Groups.SelectMany(g => g.Specs)
                .FirstOrDefault(s => providers.ContainsKey(s.Supertype) && !ready.Contains(s.Supertype));
            return orphan == null ? null : "supertipo-no-grabable:" + orphan.Supertype;
        }

        private bool CreateSharedAttributes(List<TemporaryAttributeSpec> specs, SharedTemps shared, SessionContext session)
        {
            if (specs.Count == 0) return true;
            try
            {
                var r = _tools.Invoke(DryRunSupport.CreateTempAttributes,
                    new Dictionary<string, object> { { "items", specs } }, session);
                if (r?.Success == true && r.Data is IDictionary<string, string> created)
                {
                    foreach (var kv in created) shared.Names[kv.Key] = kv.Value;
                    return true;
                }
                Log.Warn($"[DryRun] No se pudieron grabar los atributos temporales: {r?.Error}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción grabando los atributos temporales: {ex.Message}");
            }
            return false;
        }

        private void CreateSharedGroups(SharedTemps shared, DryRunResult result, SessionContext session,
            CancellationToken cancellationToken)
        {
            foreach (var spec in shared.Subtypes.Groups.SelectMany(g => g.Specs))
            {
                shared.Names[spec.Name] = TempAttrName(spec.Name);
                shared.Subtypes.Pending.Add(spec.Name);
            }
            CreateReadySubtypeGroups(shared.Subtypes, false, result, shared.Names, session, cancellationToken);
            CreateReadySubtypeGroups(shared.Subtypes, true, result, shared.Names, session, cancellationToken);
        }

        // Los grupos solo se vuelven a crear si algo que va a temporales usa sus subtipos.
        private SubtypeTempPlan FallbackSubtypes(List<ToolCallEntry> plan,
            Dictionary<string, List<ToolCallEntry>> groupActions, List<string> remaining,
            HashSet<string> reused, HashSet<string> failed)
        {
            var fallback = BuildSubtypeTempPlan(plan);
            if (fallback == null) return null;
            fallback.Groups.RemoveAll(g => failed.Contains(g.Name));
            var actions = remaining.Where(n => !reused.Contains(n)).SelectMany(n => groupActions[n]).ToList();
            return fallback.IsReferencedBy(actions) ? fallback : null;
        }

        // Lo que va a temporales necesita, también como temporales, los objetos que le dan sus atributos.
        private static void AddProviders(InMemoryPhase phase, Dictionary<string, List<ToolCallEntry>> groupActions,
            Dictionary<string, string> providers, HashSet<string> reused)
        {
            var pending = new Queue<string>(phase.Remaining.Where(n => !reused.Contains(n)));
            var seen = new HashSet<string>(pending, StringComparer.OrdinalIgnoreCase);
            Action<string> add = attribute =>
            {
                if (!providers.TryGetValue(attribute, out var owner) || !seen.Add(owner)) return;
                pending.Enqueue(owner);
                phase.Rebuild.Add(owner);
                if (phase.Remaining.Contains(owner)) return;
                phase.Remaining.Add(owner);
                Log.Info($"[Perf] dryrun modo=temporal motivo=proveedor-de-temporal objeto={owner}");
            };
            foreach (var spec in phase.Subtypes?.Groups.SelectMany(g => g.Specs) ?? Enumerable.Empty<SubtypeSpecRef>())
                add(spec.Supertype);
            while (pending.Count > 0)
                foreach (var name in InMemoryEligibility.References(groupActions[pending.Dequeue()]))
                    add(name);
        }
    }
}
