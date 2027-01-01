using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Validación en memoria: los grupos que se pueden construir sin grabar el objeto se resuelven aquí; el
    // resto sigue por el camino de temporales (fallback por grupo).
    public partial class DryRunEngine
    {
        // Devuelve los grupos que todavía necesitan temporales. 'reused': los que repiten el resultado anterior.
        private List<string> ValidateInMemoryGroups(List<string> simulated,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            IList<ToolCallEntry> plan, DryRunResult result, DryRunResult previousResult,
            SharedTemps shared, ICollection<string> reused, SessionContext session, CancellationToken cancellationToken,
            ModifiedTypes modified)
        {
            if (_tools.GetTool(DryRunSupport.ValidateInMemory) == null)
            {
                Log.Info("[Perf] dryrun modo=temporal motivo=tool-no-disponible");
                return simulated;
            }
            var remaining = new List<string>();

            foreach (var objName in simulated)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var group = groupActions[objName];
                var hash = ComputeGroupHash(group);
                // Sin cambios desde la corrida anterior: la Pasada 1 reusa ese resultado.
                if (previousResult != null && previousResult.GroupActionsHash.TryGetValue(objName, out var prev)
                    && string.Equals(prev, hash, StringComparison.Ordinal))
                {
                    remaining.Add(objName);
                    reused.Add(objName);
                    continue;
                }
                // Lo que depende de un grupo de subtipos que no se pudo crear solo daría errores derivados.
                if (shared?.Subtypes?.UsesFailedGroup(group) == true) continue;

                var watch = Stopwatch.StartNew();
                var objType = groupTypes[objName] = groupTypes[objName] ?? ResolveExistingObjectType(objName, session);
                var others = plan.Where(x => !group.Contains(x)).ToList();
                // El mismo objeto escrito con otra capitalización: cada mitad por separado no sirve.
                string reason = others.Any(x => string.Equals(GetParam(x, "objectName"), objName, StringComparison.OrdinalIgnoreCase))
                        ? "grupo-dividido"
                        : InMemoryEligibility.FallbackReason(objName, objType, group, others, shared?.Resolvable);
                // Fuera de una Transaction no se renombran las referencias a los subtipos temporales.
                if (reason == null && !IsTransactionType(objType) && shared?.Subtypes?.IsReferencedBy(group) == true)
                    reason = "usa-subtipos";
                // En memoria las variables seguirían apuntando al objeto real, sin los cambios del plan.
                if (reason == null && modified.ProvidersUsedBy(objName).Any()) reason = "usa-tipo-modificado";

                InMemoryValidationResult validation = null;
                if (reason == null)
                {
                    validation = InvokeInMemory(objName, objType, group, shared?.Names, session);
                    if (validation.Status == InMemoryValidationResult.Unsupported)
                        reason = string.IsNullOrWhiteSpace(validation.Reason) ? InMemoryValidationResult.Unsupported : validation.Reason;
                    else if (validation.Status == InMemoryValidationResult.Rejected && !validation.Conclusive
                             && InMemoryEligibility.RejectionNeedsConfirmation(objType, group))
                        reason = "confirmar-rechazo";
                }

                if (reason != null)
                {
                    Log.Info($"[Perf] dryrun modo=temporal motivo={reason} objeto={objName} ms={watch.ElapsedMilliseconds}");
                    remaining.Add(objName);
                    continue;
                }

                var errors = new List<string>();
                if (validation.Status == InMemoryValidationResult.Rejected)
                    errors.Add($"{objType}:{objName}: {validation.Error}");
                result.Errores.AddRange(errors);
                result.GroupActionsHash[objName] = hash;
                result.GroupErrors[objName] = errors;
                Log.Info($"[Perf] dryrun modo=memoria motivo={validation.Status} objeto={objName} ms={watch.ElapsedMilliseconds}");
            }
            return remaining;
        }

        private InMemoryValidationResult InvokeInMemory(string objName, string objType,
            List<ToolCallEntry> group, Dictionary<string, string> shared, SessionContext session)
        {
            try
            {
                ToolResult r;
                // Mismo lock que el camino con temporales: los atributos temporales comparten nombre. Con
                // temporales compartidos ya se tiene su lock (y los de sus grupos): no se toma otro.
                lock (GetTempLock(shared != null ? SharedAttributesLock : TempObjectName(objName, objType)))
                    r = _tools.Invoke(DryRunSupport.ValidateInMemory, new Dictionary<string, object>
                    {
                        { "objectName", objName },
                        { "objectType", objType },
                        { "actions", OrderActionsForValidation(group) },
                        { "attributeTempNames", AttributeTempNames(group) },
                        { "sharedAttributes", shared }
                    }, session);
                if (r?.Success == true && r.Data is InMemoryValidationResult data) return data;
                return Unsupported("fallo-tool:" + r?.Error);
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción validando en memoria '{objName}': {ex.Message}");
                return Unsupported("excepcion");
            }
        }

        // Atributos que el grupo puede crear (la clave "{Nombre}Id", las claves de nivel y los agregados con
        // tipo). La tool solo renombra los que todavía no existen en la KB.
        private Dictionary<string, string> AttributeTempNames(List<ToolCallEntry> group)
        {
            var names = group.Select(ActionTarget.AutoKeyAttributeName)
                // add_transaction_level crea la clave aunque no traiga tipo (Numeric por defecto).
                .Concat(group.Where(a => !string.IsNullOrWhiteSpace(GetParam(a, "dataType"))
                        || string.Equals(ToolNameNormalizer.Normalize(a.Tool), "add_transaction_level",
                            StringComparison.OrdinalIgnoreCase))
                    .Select(ActionTarget.AddedAttributeName))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return names.ToDictionary(n => n, TempAttrName, StringComparer.OrdinalIgnoreCase);
        }

        private static InMemoryValidationResult Unsupported(string reason) =>
            new InMemoryValidationResult { Status = InMemoryValidationResult.Unsupported, Reason = reason };

        // Operación por lotes del SDK mientras hay temporales (null si no está disponible).
        private IDisposable OpenBatchScope(SessionContext session)
        {
            if (_tools.GetTool(DryRunSupport.BatchScope) == null) return null;
            try
            {
                return _tools.Invoke(DryRunSupport.BatchScope, new Dictionary<string, object>(), session)?.Data
                    as IDisposable;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] No se pudo abrir la operación por lotes: {ex.Message}");
                return null;
            }
        }

        private void CloseBatchScope(IDisposable scope)
        {
            try { scope?.Dispose(); }
            catch (Exception ex) { Log.Warn($"[DryRun] No se pudo cerrar la operación por lotes: {ex.Message}"); }
        }

        // Borra de una vez los temporales. Devuelve los nombres que NO quedaron borrados (van por el camino
        // de reintentos); sin la tool, o si falla, devuelve todos.
        private HashSet<string> DeleteInOneCall(List<TemporaryRef> items, SessionContext session)
        {
            var all = new HashSet<string>(items.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
            if (items.Count == 0 || _tools.GetTool(DryRunSupport.DeleteTemporaries) == null) return all;
            try
            {
                var r = _tools.Invoke(DryRunSupport.DeleteTemporaries,
                    new Dictionary<string, object> { { "items", items } }, session);
                if (r?.Success == true && r.Data is IEnumerable<string> left)
                    return new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
                Log.Warn($"[DryRun] Borrado conjunto de temporales falló: {r?.Error}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción en el borrado conjunto de temporales: {ex.Message}");
            }
            return all;
        }
    }
}
