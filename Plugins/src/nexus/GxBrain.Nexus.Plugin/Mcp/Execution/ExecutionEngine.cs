using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Ejecuta las actions de escritura en orden, captura su operación inversa para rollback,
    /// y revierte todo si alguna falla. 1 reintento automático por action ante error técnico
    /// (plan §8).
    /// </summary>
    public class ExecutionEngine : IExecutionEngine
    {
        private static readonly GxLogger Log = GxLogger.For<ExecutionEngine>();

        private readonly IGxToolsWrapper _tools;
        private readonly RollbackManager _rollback;

        // Bug real, catastrófico, reproducido: antes este motor armaba un RollbackManager NUEVO y LOCAL
        // en cada Execute() (se tiraba al terminar la llamada) — completamente desconectado del
        // RollbackManager compartido que PhaseOrchestrator usa para "deshacer todas las fases" (checkpoint
        // + RollbackToCheckpoint). Resultado: cuando una fase posterior fallaba y el sistema decía
        // "se revirtieron N fases", en realidad el checkpoint compartido SIEMPRE estaba vacío (nadie
        // empujaba nada ahí) — no se revertía NADA de fases anteriores, aunque el mensaje dijera lo
        // contrario. El objeto ya creado/modificado quedaba en la KB real, engañando al usuario.
        // Fix: recibir el MISMO RollbackManager que usa PhaseOrchestrator, y usar checkpoints (no
        // RollbackAll) para que el rollback LOCAL de esta llamada (retry inmediato) no se lleve puesto
        // lo que fases anteriores ya empujaron ahí — pero SÍ quede disponible para un rollback de fases
        // más adelante.
        // En el plugin siempre viene (login obligatorio); null solo en pruebas del motor.
        private readonly Func<bool> _sessionGate;

        // true en el hilo que no puede quedarse esperando el candado de escritura (el de UI).
        private readonly Func<bool> _mustNotBlock;

        private static readonly TimeSpan NonBlockingWait = TimeSpan.FromSeconds(2);

        // Agrupa los eventos de guardado del SDK mientras se aplica el plan (null = sin agrupar).
        private readonly Func<IDisposable> _batchScope;

        public ExecutionEngine(IGxToolsWrapper tools, RollbackManager rollback, Func<bool> sessionGate = null,
            Func<bool> mustNotBlock = null, Func<IDisposable> batchScope = null)
        {
            _batchScope = batchScope ?? SdkBatchScope.Open;
            _sessionGate = sessionGate;
            _mustNotBlock = mustNotBlock;
            _tools    = tools    ?? throw new ArgumentNullException(nameof(tools));
            _rollback = rollback ?? throw new ArgumentNullException(nameof(rollback));
        }

        /// <summary>Aviso tras cada acción aplicada con éxito (para mostrar el avance); nunca detiene la ejecución.</summary>
        public Action<ToolCallEntry> ActionApplied { get; set; }

        /// <summary>
        /// El llamador deshace todo con una transacción: ante un fallo no se deshace acción por acción
        /// (borrar dejaría copias en la papelera, que la transacción no revierte).
        /// </summary>
        public bool CallerUndoes { get; set; }

        private void NotifyApplied(ToolCallEntry action)
        {
            try { ActionApplied?.Invoke(action); }
            catch (Exception ex) { Log.Warn($"[ExecutionEngine] El aviso de avance falló: {ex.Message}"); }
        }

        public ExecuteResult Execute(SessionContext session, IEnumerable<ToolCallEntry> actions)
            => Execute(session, actions, false);

        /// <summary>Escritura ajena al plan de fases activo (agentes autónomos): abortarlo no la deshace.</summary>
        public ExecuteResult ExecuteOutsidePlan(SessionContext session, IEnumerable<ToolCallEntry> actions)
            => Execute(session, actions, true);

        private ExecuteResult Execute(SessionContext session, IEnumerable<ToolCallEntry> actions, bool outsidePlan)
        {
            // Se comprueba al entrar: una aplicación ya iniciada termina entera (no queda a medias).
            if (_sessionGate != null && !_sessionGate())
            {
                Log.Warn("[Login] Ejecución de plan bloqueada: no hay sesión de GitHub.");
                return new ExecuteResult { Success = false, Error = GxBrain.Nexus.Tools.Tools.LoginTools.LoginToolNames.RequiredMessage };
            }

            // Capturada antes de esperar el candado: una cancelación pedida durante la espera también vale.
            var owner = outsidePlan ? RollbackManager.OutsidePlan : _rollback.ActiveOwner;
            int cancelGeneration = _rollback.CancelGenerationFor(owner);
            bool taken = false;
            try
            {
                if (_mustNotBlock?.Invoke() == true) Monitor.TryEnter(_rollback.SyncRoot, NonBlockingWait, ref taken);
                else Monitor.Enter(_rollback.SyncRoot, ref taken);
                if (!taken)
                {
                    Log.Warn("[ExecutionEngine] Hay otra escritura o reversión en curso: ejecución no iniciada.");
                    return new ExecuteResult { Success = false, Error = "Hay otra escritura o reversión en curso en la KB. Reintenta cuando termine." };
                }
                var scope = _batchScope();
                try
                {
                    return ExecuteLocked(session, actions, owner, cancelGeneration);
                }
                finally
                {
                    CloseScope(scope);
                }
            }
            finally
            {
                if (taken) Monitor.Exit(_rollback.SyncRoot);
            }
        }

        private static void CloseScope(IDisposable scope)
        {
            try { scope?.Dispose(); }
            catch (Exception ex) { Log.Warn($"[ExecutionEngine] No se pudo cerrar la operación por lotes del SDK: {ex.Message}"); }
        }

        private bool IsCancelled(string owner, int cancelGeneration)
            => _rollback.IsCancelRequested(owner) || _rollback.CancelGenerationFor(owner) != cancelGeneration;

        // Sin rollback propio: quien canceló deshace desde su checkpoint, que incluye estas entradas.
        private static ExecuteResult Cancelled(List<string> executed)
        {
            Log.Warn($"[ExecutionEngine] Ejecución cancelada tras {executed.Count} tool(s).");
            return new ExecuteResult { Success = false, ExecutedTools = executed, Error = "Ejecución cancelada." };
        }

        private ExecuteResult ExecuteLocked(SessionContext session, IEnumerable<ToolCallEntry> actions, string owner,
            int cancelGeneration)
        {
            var actionList       = actions as IList<ToolCallEntry> ?? new List<ToolCallEntry>(actions ?? new List<ToolCallEntry>());
            var executed         = new List<string>();
            var resultData       = new List<object>();
            var localCheckpoint  = _rollback.SaveCheckpoint();

            // Objetos que este MISMO plan crea (tienen su propio create_object en la lista). Para una
            // acción posterior sobre uno de estos objetos (set_part_content/add_rule/add_event), el
            // "antes" para el rollback es, por definición, vacío — no hace falta una lectura real contra
            // el SDK para saberlo. Optimización de performance real: un plan típico de "crear objeto +
            // llenar sus parts" pagaba una llamada de LECTURA extra por cada part antes de cada
            // ESCRITURA, duplicando las llamadas al SDK real para el caso más común de todos.
            var createdInThisPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actionList)
            {
                if (string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase))
                {
                    var n = GetParam(a, "objectName");
                    if (!string.IsNullOrWhiteSpace(n)) createdInThisPlan.Add(n);
                }
            }

            Log.Info($"[ExecutionEngine] Iniciando ejecución. Sesión={session?.SessionId}.");
            var attributeUndo = new AttributeUndoBuilder(_tools, session);
            // Objetos creados aquí con deshacer registrado: borrarlos revierte todo lo que se les haga después.
            var createdWithUndo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actionList) StripInternalParameters(a);
            // Crear y mover un objeto nuevo es una sola creación en el destino (ver CreateMoveFolding).
            var folding = CreateMoveFolding.Fold(actionList);
            actionList = folding.Actions;

            int noBatchUntil = 0; // lote que falló: sus acciones van una por una
            for (int i = 0; i < actionList.Count; i++)
            {
                var action = actionList[i];
                if (IsCancelled(owner, cancelGeneration)) return Cancelled(executed);
                int deletes = DeleteBatch.Length(actionList, i);
                if (deletes > 1 && _tools.GetTool(InternalToolNames.DeleteObjects) != null)
                {
                    var failure = ExecuteDeleteBatch(session, actionList, i, deletes, owner, localCheckpoint,
                        createdWithUndo, executed, resultData);
                    if (failure != null) return failure;
                    i += deletes - 1;
                    continue;
                }
                if (i >= noBatchUntil)
                {
                    int count = TransactionBatch.Length(actionList, i);
                    if (count > 1)
                    {
                        if (TryExecuteBatch(session, actionList, i, count, owner, createdInThisPlan, createdWithUndo,
                                ref attributeUndo, executed, resultData))
                        {
                            i += count - 1;
                            continue;
                        }
                        noBatchUntil = i + count;
                    }
                }
                var actionEntries = new List<RollbackEntry>();
                try
                {
                    action.Tool = ToolNameNormalizer.Normalize(action.Tool);

                    // Capturar estado previo para rollback (solo tools que modifican)
                    // Atributos que crea la acción (se borran al final del rollback, ver AttributeUndoBuilder).
                    var actionObject = GetParam(action, "objectName");
                    foreach (var attrUndo in attributeUndo.Build(action, actionObject != null && createdInThisPlan.Contains(actionObject)))
                        Register(attrUndo, owner, actionEntries);
                    // El de delete_object se arma después: un borrado fallido no debe restaurar nada.
                    bool isDelete = action.Tool == "delete_object";
                    var undoEntry = isDelete || CallerUndoes ? null : BuildUndoEntry(action, session, createdInThisPlan);
                    if (undoEntry != null) Register(undoEntry, owner, actionEntries);

                    Log.Info($"[ExecutionEngine] Ejecutando '{action.Tool}'.");
                    var result = _tools.Invoke(action.Tool, action.Parameters, session);

                    // 1 reintento automático solo ante error transitorio (plan §8): repetir un error de validación
                    // o "no existe" da lo mismo.
                    if (!result.Success && TransientError.IsTransient(result.Error))
                    {
                        Log.Warn($"[ExecutionEngine] '{action.Tool}' falló: {result.Error}. Reintentando 1 vez.");
                        result = _tools.Invoke(action.Tool, action.Parameters, session);
                    }

                    if (!result.Success)
                    {
                        Log.Warn($"[ExecutionEngine] '{action.Tool}' falló: {result.Error}. Rollback.");
                        return FailAndRollback(session, localCheckpoint, actionEntries, executed, action.Tool, result.Error);
                    }

                    if (isDelete)
                    {
                        var restore = BuildDeleteUndo(action, result);
                        if (restore != null) Register(restore, owner, actionEntries);
                    }
                    if (action.Tool == "create_object" && undoEntry != null && actionObject != null)
                        createdWithUndo.Add(actionObject);
                    if (actionEntries.Count == 0 && !CallerUndoes) MarkIrreversible(action, owner, createdWithUndo);

                    executed.Add(action.Tool);
                    resultData.Add(result.Data);
                    NotifyApplied(action);
                }
                catch (Exception ex)
                {
                    Log.Error($"[ExecutionEngine] Excepción en '{action.Tool}'.", ex);
                    return FailAndRollback(session, localCheckpoint, actionEntries, executed, action.Tool, ex.Message);
                }
            }

            if (IsCancelled(owner, cancelGeneration)) return Cancelled(executed);
            // Los movimientos plegados se informan en su posición: ejecutadas y resultados van alineados al plan.
            foreach (var f in folding.Folded)
            {
                executed.Insert(f.Index, "move_object_to_folder");
                resultData.Insert(f.Index, new { objectName = GetParam(f.Move, "objectName"), movedTo = GetParam(f.Move, "targetFolder") });
            }
            Log.Info($"[ExecutionEngine] Ejecución exitosa: {executed.Count} tool(s).");
            return new ExecuteResult { Success = true, ExecutedTools = executed, ResultData = resultData };
        }

        // Acciones que arman una misma Transaction con un solo Save (ver TransactionBatch). false = no se
        // pudo: no quedó nada escrito y el llamador las ejecuta una por una (mismos mensajes de error).
        private bool TryExecuteBatch(SessionContext session, IList<ToolCallEntry> actionList, int start, int count,
            string owner, HashSet<string> createdInThisPlan, HashSet<string> createdWithUndo,
            ref AttributeUndoBuilder attributeUndo, List<string> executed, List<object> resultData)
        {
            if (_tools.GetTool(InternalToolNames.BuildTransaction) == null) return false;
            var entries = new List<RollbackEntry>();
            try
            {
                // Copia: si el lote falla, el registro de atributos del plan no debe quedar alterado.
                var undo = attributeUndo.Fork();
                var withoutUndo = new List<ToolCallEntry>();
                var created = new List<string>();
                for (int k = start; k < start + count; k++)
                {
                    var action = actionList[k];
                    action.Tool = ToolNameNormalizer.Normalize(action.Tool);
                    var actionObject = GetParam(action, "objectName");
                    int before = entries.Count;
                    entries.AddRange(undo.Build(action, actionObject != null && createdInThisPlan.Contains(actionObject)));
                    var undoEntry = BuildUndoEntry(action, session, createdInThisPlan);
                    if (undoEntry != null) entries.Add(undoEntry);
                    if (entries.Count == before) withoutUndo.Add(action);
                    else if (action.Tool == "create_object" && undoEntry != null && actionObject != null) created.Add(actionObject);
                }

                Log.Info($"[ExecutionEngine] Ejecutando {count} acciones sobre '{GetParam(actionList[start], "objectName")}' con un solo guardado.");
                var result = TransactionBatch.Invoke(_tools, actionList, start, count, session);
                if (result.Success && result.Data is TransactionBatchResult batch)
                {
                    foreach (var entry in entries) { entry.Owner = owner; _rollback.Push(entry); }
                    createdWithUndo.UnionWith(created);
                    foreach (var action in withoutUndo) MarkIrreversible(action, owner, createdWithUndo);
                    attributeUndo = undo;
                    for (int k = start; k < start + count; k++) executed.Add(actionList[k].Tool);
                    resultData.AddRange(batch.Results);
                    for (int k = start; k < start + count; k++) NotifyApplied(actionList[k]);
                    return true;
                }
                Log.Warn($"[ExecutionEngine] El guardado conjunto falló: {result.Error}. Se ejecuta acción por acción.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] Excepción en el guardado conjunto: {ex.Message}. Se ejecuta acción por acción.");
            }

            // Red de seguridad: si la tool no logró borrar algún atributo que grabó, se borra ahora.
            var checkpoint = _rollback.SaveCheckpoint();
            foreach (var entry in entries)
            {
                if (!entry.Deferred) continue;
                entry.BestEffort = true;
                entry.Owner = owner;
                _rollback.Push(entry);
            }
            _rollback.RollbackToCheckpoint(checkpoint, session, _tools);
            return false;
        }

        // delete_object seguidos: una sola operación del SDK (ver DeleteBatch). null = se borraron todos.
        private ExecuteResult ExecuteDeleteBatch(SessionContext session, IList<ToolCallEntry> actionList, int start,
            int count, string owner, int localCheckpoint, HashSet<string> createdWithUndo, List<string> executed,
            List<object> resultData)
        {
            var actions = new List<ToolCallEntry>();
            for (int k = start; k < start + count; k++)
            {
                actionList[k].Tool = ToolNameNormalizer.Normalize(actionList[k].Tool);
                actions.Add(actionList[k]);
            }
            var none = new List<RollbackEntry>();
            try
            {
                Log.Info($"[ExecutionEngine] Ejecutando {count} borrados en una sola operación.");
                var parameters = new Dictionary<string, object> { { "actions", actions } };
                var result = _tools.Invoke(InternalToolNames.DeleteObjects, parameters, session);
                if (!result.Success && TransientError.IsTransient(result.Error))
                    result = _tools.Invoke(InternalToolNames.DeleteObjects, parameters, session);
                if (!result.Success)
                    return FailAndRollback(session, localCheckpoint, none, executed, "delete_object", result.Error);

                var data = JObject.FromObject(result.Data);
                var deleted = data["deleted"] as JArray ?? new JArray();
                var error = data["error"]?.ToString();
                foreach (var action in actions)
                {
                    var name = GetParam(action, "objectName");
                    var type = GetParam(action, "objectType");
                    var item = deleted.FirstOrDefault(d =>
                        string.Equals(d["objectName"]?.ToString(), name, StringComparison.OrdinalIgnoreCase)
                        && (string.IsNullOrWhiteSpace(type)
                            || string.Equals(d["objectType"]?.ToString(), type, StringComparison.OrdinalIgnoreCase)));
                    if (item == null) continue;

                    var single = ToolResult.Ok(new
                    {
                        deleted = $"{item["objectType"]}:{name}",
                        recycled = item.Value<bool>("recycled")
                    });
                    // Fuera de las entradas de "la acción que falló": si no se puede restaurar, se informa.
                    var restore = BuildDeleteUndo(action, single);
                    if (restore != null)
                    {
                        restore.Owner = owner;
                        _rollback.Push(restore);
                    }
                    else MarkIrreversible(action, owner, createdWithUndo);
                    executed.Add(action.Tool);
                    resultData.Add(single.Data);
                    NotifyApplied(action);
                }
                return string.IsNullOrEmpty(error)
                    ? null
                    : FailAndRollback(session, localCheckpoint, none, executed, "delete_object", error);
            }
            catch (Exception ex)
            {
                Log.Error("[ExecutionEngine] Excepción en el borrado conjunto.", ex);
                return FailAndRollback(session, localCheckpoint, none, executed, "delete_object", ex.Message);
            }
        }

        private void Register(RollbackEntry entry, string owner, List<RollbackEntry> actionEntries)
        {
            entry.Owner = owner;
            _rollback.Push(entry);
            actionEntries.Add(entry);
        }

        // Escritura aplicada sin inversa: queda anotada para que el rollback la informe en vez de dar todo
        // por revertido.
        private void MarkIrreversible(ToolCallEntry action, string owner, HashSet<string> createdWithUndo)
        {
            if (!_tools.IsWriteTool(action.Tool)) return;
            var name = ActionTarget.NameOf(action);
            if (name != null && createdWithUndo.Contains(name)) return;
            var entry = IrreversibleEntry(action);
            entry.Owner = owner;
            _rollback.Push(entry);
        }

        internal static RollbackEntry IrreversibleEntry(ToolCallEntry action) => new RollbackEntry
        {
            Irreversible = true,
            Description = $"{action.Tool} {ActionTarget.TypeOf(action)}:{ActionTarget.NameOf(action)}",
            Parameters = new Dictionary<string, object>
            {
                { "objectName", ActionTarget.NameOf(action) },
                { "objectType", ActionTarget.TypeOf(action) }
            }
        };

        // 'rollback' y 'checkOnly' son de uso interno del motor: un plan no puede pedir un borrado con ellos.
        private static void StripInternalParameters(ToolCallEntry action)
        {
            var tool = ToolNameNormalizer.Normalize(action?.Tool);
            // Con validateOnly o captureState la escritura no se haría.
            if (tool == "update_object_property") action?.Parameters?.Remove("validateOnly");
            action?.Parameters?.Remove(UndoParameters.Capture);
            action?.Parameters?.Remove(UndoParameters.Restore);
            if (action?.Parameters == null
                || (tool != "create_subtype_group" && tool != "add_subtype" && tool != "add_transaction_level")) return;
            action.Parameters.Remove("rollback");
            action.Parameters.Remove("checkOnly");
        }

        // restore_object solo tiene algo que restaurar si el borrado pasó por la papelera.
        private RollbackEntry BuildDeleteUndo(ToolCallEntry action, ToolResult result)
        {
            var objName = GetParam(action, "objectName");
            var objType = GetParam(action, "objectType");
            if (string.Equals(GetParam(action, "skipRecycleBin"), bool.TrueString, StringComparison.OrdinalIgnoreCase))
                return null;
            // Sin copia en la papelera de este borrado no hay qué restaurar (restore_object traería otra versión).
            if (!string.Equals(ReadField(result, "recycled"), bool.TrueString, StringComparison.OrdinalIgnoreCase))
                return null;
            if (string.IsNullOrWhiteSpace(objType))
            {
                // delete_object informa "Tipo:Nombre" cuando detecta el tipo.
                var deleted = ReadField(result, "deleted");
                int colon = deleted?.IndexOf(':') ?? -1;
                if (colon <= 0) return null;
                objType = deleted.Substring(0, colon);
            }
            return new RollbackEntry
            {
                Tool        = "restore_object",
                Description = $"undo delete_object {objType}:{objName}",
                Parameters  = new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }
            };
        }

        private string ReadField(ToolResult result, string field)
        {
            try
            {
                return result?.Data == null ? null : JObject.FromObject(result.Data)[field]?.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] Resultado sin '{field}' legible: {ex.Message}");
                return null;
            }
        }

        // null = no se pudo comprobar (no registrar un deshacer que podría tocar algo del usuario).
        private bool? ObjectExists(string objName, string objType, SessionContext session)
        {
            var result = _tools.Invoke("check_object_exists", new Dictionary<string, object>
            {
                { "objectName", objName },
                { "objectType", objType }
            }, session);
            if (result?.Success == true && bool.TryParse(ReadField(result, "exists"), out var exists)) return exists;
            Log.Warn($"[ExecutionEngine] No se pudo comprobar si '{objType}:{objName}' existe ({result?.Error}).");
            return null;
        }

        // true solo si se comprobó que el objeto no tiene la variable.
        private bool VariableIsNew(string varName, string objName, string objType, SessionContext session)
        {
            try
            {
                var result = _tools.Invoke("get_variables_part", new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }, session);
                if (result?.Success != true || result.Data == null
                    || !(JObject.FromObject(result.Data)["variables"] is JArray variables)) return false;
                foreach (var v in variables)
                    if (string.Equals(v["name"]?.ToString(), varName, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] No se pudieron leer las variables de '{objType}:{objName}': {ex.Message}");
                return false;
            }
        }

        // Rollback local de esta ejecución. RolledBack solo si se deshizo todo; lo pendiente va en Error.
        private ExecuteResult FailAndRollback(SessionContext session, int checkpoint, List<RollbackEntry> failedActionEntries,
            List<string> executed, string failedTool, string error)
        {
            if (CallerUndoes)
                return new ExecuteResult { Success = false, ExecutedTools = executed, FailedTool = failedTool, Error = error };

            // La acción que falló pudo no escribir nada. delete_object ya distingue "no existe".
            foreach (var e in failedActionEntries)
                if (e.Tool != "delete_object") e.BestEffort = true;

            var undone = _rollback.RollbackToCheckpoint(checkpoint, session, _tools, out var pending);
            Log.Info($"[ExecutionEngine] Rollback local: {undone} operación(es) deshecha(s).");

            return new ExecuteResult
            {
                Success       = false,
                ExecutedTools = executed,
                FailedTool    = failedTool,
                RolledBack    = pending.Count == 0,
                Error         = pending.Count == 0 ? error : $"{error} | No se pudo deshacer: {string.Join("; ", pending)}"
            };
        }

        // ── Construcción de entradas de rollback ──────────────────────────────

        private RollbackEntry BuildUndoEntry(ToolCallEntry action, SessionContext session,
            HashSet<string> createdInThisPlan)
        {
            var objName = GetParam(action, "objectName");
            var objType = GetParam(action, "objectType");
            // El objeto se crea en ESTE MISMO plan — su "antes" es, por definición, vacío. Ahorra la
            // lectura real contra el SDK que de otro modo pagaría cada set_part_content/add_rule/add_event
            // sobre un objeto que el plan recién creó unas líneas antes (el caso más común de todos).
            var isFreshObject = objName != null && createdInThisPlan.Contains(objName);

            switch (action.Tool)
            {
                case "create_object":
                    // Si ya existía, la acción falla y el deshacer borraría un objeto del usuario.
                    if (ObjectExists(objName, objType, session) != false) return null;
                    return new RollbackEntry
                    {
                        Tool        = "delete_object",
                        Description = $"undo create_object {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "confirm",    true }
                        }
                    };

                case "set_part_content":
                {
                    var partName = GetParam(action, "partName");
                    var before   = isFreshObject ? string.Empty : ReadPartContent(partName, objName, objType, session);
                    if (before == null) return null;
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo set_part_content {objType}:{objName}/{partName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   partName },
                            { "content",    before }
                        }
                    };
                }

                case "suggest_code_hunks":
                {
                    var partName = GetParam(action, "partName");
                    var before   = isFreshObject ? string.Empty : ReadPartContent(partName, objName, objType, session);
                    if (before == null) return null;
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo suggest_code_hunks {objType}:{objName}/{partName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   partName },
                            { "content",    before }
                        }
                    };
                }

                case "add_rule":
                {
                    var before = isFreshObject ? string.Empty : ReadPartContent("RulesPart", objName, objType, session);
                    if (before == null) return null;
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo add_rule in {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   "RulesPart" },
                            { "content",    before }
                        }
                    };
                }

                case "add_event":
                {
                    var before = isFreshObject ? string.Empty : ReadPartContent("EventsPart", objName, objType, session);
                    if (before == null) return null;
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo add_event in {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   "EventsPart" },
                            { "content",    before }
                        }
                    };
                }

                case "rename_object":
                {
                    // Solo si A existe y B no: si no, la acción falla y el deshacer renombraría otro objeto.
                    var newName = GetParam(action, "newObjectName");
                    if (ObjectExists(objName, objType, session) != true) return null;
                    if (!string.Equals(objName, newName, StringComparison.OrdinalIgnoreCase)
                        && ObjectExists(newName, objType, session) != false) return null;
                    return new RollbackEntry
                    {
                        Tool        = "rename_object",
                        Description = $"undo rename_object {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName",    GetParam(action, "newObjectName") },
                            { "objectType",    objType },
                            { "newObjectName", objName }
                        }
                    };
                }

                case "move_object_to_folder":
                {
                    var originalFolder = ReadObjectModule(objName, objType, session);
                    if (string.IsNullOrEmpty(originalFolder))
                    {
                        Log.Warn($"[ExecutionEngine] move_object_to_folder: no se pudo leer carpeta original de '{objType}:{objName}'. Rollback no disponible.");
                        return null;
                    }
                    return new RollbackEntry
                    {
                        Tool        = "move_object_to_folder",
                        Description = $"undo move_object_to_folder {objType}:{objName} → {originalFolder}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName",   objName },
                            { "objectType",   objType },
                            { "targetFolder", originalFolder }
                        }
                    };
                }

                case "add_variable":
                case "add_sdt_variable":
                {
                    // Inversa de agregar una variable = quitarla (remove_variable). Antes no había rollback
                    // → las variables quedaban huérfanas si una acción posterior fallaba.
                    var varName = GetParam(action, "variableName");
                    if (string.IsNullOrWhiteSpace(varName)) return null;
                    // Si ya existía, la acción falla y el deshacer quitaría una variable del usuario.
                    if (!isFreshObject && !VariableIsNew(varName, objName, objType, session)) return null;
                    return new RollbackEntry
                    {
                        Tool        = "remove_variable",
                        Description = $"undo {action.Tool} &{varName} in {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName",   objName },
                            { "objectType",   objType },
                            { "variableName", varName }
                        }
                    };
                }

                // SubType Group: la misma tool con rollback=true borra lo que creó (grupo y atributos
                // subtipo, o el subtipo agregado). Solo borra atributos que son subtipos.
                // El deshacer se registra ANTES de ejecutar: si el grupo o un subtipo ya existen, la
                // acción va a fallar sin crear nada, y un deshacer borraría lo preexistente. Por eso solo
                // se registra si la verificación contra la KB (validateOnly + checkKb) pasa.
                case "create_subtype_group":
                case "add_subtype":
                {
                    var check = new Dictionary<string, object>(action.Parameters ?? new Dictionary<string, object>());
                    check["validateOnly"] = true;
                    check["checkKb"] = true;
                    var pre = _tools.Invoke(action.Tool, check, session);
                    if (!pre.Success)
                    {
                        Log.Info($"[ExecutionEngine] {action.Tool}: sin deshacer registrado ({pre.Error}).");
                        return null;
                    }
                    var undoParams = new Dictionary<string, object>(action.Parameters ?? new Dictionary<string, object>());
                    undoParams["rollback"] = true;
                    undoParams.Remove("validateOnly");
                    return new RollbackEntry
                    {
                        Tool        = action.Tool,
                        Description = $"undo {action.Tool} {GetParam(action, "groupName")}",
                        // Los subtipos se borran después de sacar Transactions y atributos que los usan.
                        Deferred    = true,
                        Parameters  = undoParams
                    };
                }

                // Cambian valores de un objeto: se captura lo que hay antes (ver UndoState). Si el objeto lo
                // crea este plan, borrarlo ya lo revierte.
                case "update_object_property":
                case "set_webform_content":
                case "set_usercontrol_source":
                case "add_urlrewrite_rule":
                case "add_menu_option":
                case "add_theme_color":
                case "add_dataselector_condition":
                case "add_external_method":
                case "cleanup_design":
                case "add_sdt_item":
                case "add_sdt_level":
                case "remove_variable":
                    return isFreshObject ? null : BuildStateUndo(action, session);

                case "restore_object":
                    // Solo si no existía: restaurar encima de uno existente no se deshace borrándolo.
                    if (ObjectExists(objName, objType, session) != false) return null;
                    return new RollbackEntry
                    {
                        Tool        = "delete_object",
                        Description = $"undo restore_object {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "confirm",    true }
                        }
                    };

                case "table_manage_index":
                    return IndexUndoBuilder.Build(action, _tools, session);

                // add_transaction_attribute / add_transaction_level: su deshacer lo arma AttributeUndoBuilder.
                default:
                    return null;
            }
        }

        // null = no se pudo capturar (la acción queda anotada como no reversible).
        private RollbackEntry BuildStateUndo(ToolCallEntry action, SessionContext session)
        {
            var capture = new Dictionary<string, object>(action.Parameters ?? new Dictionary<string, object>())
            {
                [UndoParameters.Capture] = true
            };
            var result = _tools.Invoke(action.Tool, capture, session);
            if (result?.Success != true || !(result.Data is UndoState state))
            {
                Log.Warn($"[ExecutionEngine] {action.Tool}: no se pudo capturar el estado previo ({result?.Error}).");
                return null;
            }
            var undo = new Dictionary<string, object>(action.Parameters) { [UndoParameters.Restore] = state };
            return new RollbackEntry
            {
                Tool        = action.Tool,
                Description = $"undo {action.Tool} {ActionTarget.TypeOf(action)}:{ActionTarget.NameOf(action)}",
                Parameters  = undo
            };
        }

        // null = no se pudo leer (o part sin soporte): no hay con qué restaurar.
        private string ReadPartContent(string partName, string objName, string objType, SessionContext session)
        {
            string readTool, resultKey;

            switch (partName)
            {
                case "SourcePart":             readTool = "get_source_part";    resultKey = "source";    break;
                case "RulesPart":              readTool = "get_rules_part";     resultKey = "rules";     break;
                case "EventsPart":             readTool = "get_events_part";    resultKey = "events";    break;
                case "ServiceGroupSourcePart": readTool = "get_source_part";    resultKey = "source";    break;
                case "DocumentationPart":      readTool = "get_part_content";   resultKey = "content";   break;
                default: return null;
            }

            try
            {
                var result = _tools.Invoke(readTool, new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType },
                    { "partName",   partName }
                }, session);

                if (!result.Success || result.Data == null) return null;

                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return jObj[resultKey]?.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] No se pudo leer '{partName}' de '{objType}:{objName}': {ex.Message}");
                return null;
            }
        }

        private string ReadObjectModule(string objName, string objType, SessionContext session)
        {
            try
            {
                var result = _tools.Invoke("get_object_properties",
                    new Dictionary<string, object>
                    {
                        { "objectName", objName },
                        { "objectType", objType }
                    }, session);
                if (!result.Success || result.Data == null) return null;
                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return jObj["module"]?.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] ReadObjectModule('{objType}:{objName}'): {ex.Message}");
                return null;
            }
        }

        private static string GetParam(ToolCallEntry action, string key)
        {
            if (action.Parameters == null) return null;
            return action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }
    }
}
