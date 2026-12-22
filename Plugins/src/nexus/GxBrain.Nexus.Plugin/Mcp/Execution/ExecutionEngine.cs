using System;
using System.Collections.Generic;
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

        public ExecutionEngine(IGxToolsWrapper tools, RollbackManager rollback, Func<bool> sessionGate = null)
        {
            _sessionGate = sessionGate;
            _tools    = tools    ?? throw new ArgumentNullException(nameof(tools));
            _rollback = rollback ?? throw new ArgumentNullException(nameof(rollback));
        }

        public ExecuteResult Execute(SessionContext session, IEnumerable<ToolCallEntry> actions)
        {
            // Se comprueba al entrar: una aplicación ya iniciada termina entera (no queda a medias).
            if (_sessionGate != null && !_sessionGate())
            {
                Log.Warn("[Login] Ejecución de plan bloqueada: no hay sesión de GitHub.");
                return new ExecuteResult { Success = false, Error = GxBrain.Nexus.Tools.Tools.LoginTools.LoginToolNames.RequiredMessage };
            }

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

            foreach (var action in actionList)
            {
                try
                {
                    action.Tool = ToolNameNormalizer.Normalize(action.Tool);

                    // Capturar estado previo para rollback (solo tools que modifican)
                    var undoEntry = BuildUndoEntry(action, session, createdInThisPlan);
                    if (undoEntry != null) _rollback.Push(undoEntry);

                    Log.Info($"[ExecutionEngine] Ejecutando '{action.Tool}'.");
                    var result = _tools.Invoke(action.Tool, action.Parameters, session);

                    // 1 reintento automático ante error técnico (plan §8).
                    if (!result.Success)
                    {
                        Log.Warn($"[ExecutionEngine] '{action.Tool}' falló: {result.Error}. Reintentando 1 vez.");
                        result = _tools.Invoke(action.Tool, action.Parameters, session);
                    }

                    if (!result.Success)
                    {
                        Log.Warn($"[ExecutionEngine] '{action.Tool}' falló tras reintento: {result.Error}. Rollback.");
                        var undone = _rollback.RollbackToCheckpoint(localCheckpoint, session, _tools);
                        Log.Info($"[ExecutionEngine] Rollback local: {undone} operación(es) deshecha(s).");

                        return new ExecuteResult
                        {
                            Success       = false,
                            ExecutedTools = executed,
                            FailedTool    = action.Tool,
                            RolledBack    = true,
                            Error         = result.Error
                        };
                    }

                    executed.Add(action.Tool);
                    resultData.Add(result.Data);
                }
                catch (Exception ex)
                {
                    Log.Error($"[ExecutionEngine] Excepción en '{action.Tool}'.", ex);
                    var undone = _rollback.RollbackToCheckpoint(localCheckpoint, session, _tools);
                    Log.Info($"[ExecutionEngine] Rollback local: {undone} operación(es) deshecha(s).");

                    return new ExecuteResult
                    {
                        Success       = false,
                        ExecutedTools = executed,
                        FailedTool    = action.Tool,
                        RolledBack    = true,
                        Error         = ex.Message
                    };
                }
            }

            Log.Info($"[ExecutionEngine] Ejecución exitosa: {executed.Count} tool(s).");
            return new ExecuteResult { Success = true, ExecutedTools = executed, ResultData = resultData };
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
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo set_part_content {objType}:{objName}/{partName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   partName },
                            // before puede venir null (part recién creada, todavía vacía) — la tool real
                            // exige 'content' no nulo, así que null se normaliza a "" (restaura a vacío).
                            { "content",    before ?? string.Empty }
                        }
                    };
                }

                case "suggest_code_hunks":
                {
                    var partName = GetParam(action, "partName");
                    var before   = isFreshObject ? string.Empty : ReadPartContent(partName, objName, objType, session);
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo suggest_code_hunks {objType}:{objName}/{partName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   partName },
                            { "content",    before ?? string.Empty }
                        }
                    };
                }

                case "add_rule":
                {
                    var before = isFreshObject ? string.Empty : ReadPartContent("RulesPart", objName, objType, session);
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo add_rule in {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   "RulesPart" },
                            // before puede venir null (part recién creada, todavía vacía) — la tool real
                            // exige 'content' no nulo, así que null se normaliza a "" (restaura a vacío).
                            { "content",    before ?? string.Empty }
                        }
                    };
                }

                case "add_event":
                {
                    var before = isFreshObject ? string.Empty : ReadPartContent("EventsPart", objName, objType, session);
                    return new RollbackEntry
                    {
                        Tool        = "set_part_content",
                        Description = $"undo add_event in {objType}:{objName}",
                        Parameters  = new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName",   "EventsPart" },
                            // before puede venir null (part recién creada, todavía vacía) — la tool real
                            // exige 'content' no nulo, así que null se normaliza a "" (restaura a vacío).
                            { "content",    before ?? string.Empty }
                        }
                    };
                }

                case "rename_object":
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

                case "delete_object":
                    // delete_object guarda en papelera antes de borrar → restore_object es la inversa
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

                // add_transaction_attribute: afecta modelo físico de tabla — sin rollback
                default:
                    return null;
            }
        }

        private string ReadPartContent(string partName, string objName, string objType, SessionContext session)
        {
            string readTool, resultKey;

            switch (partName)
            {
                case "SourcePart":             readTool = "get_source_part";    resultKey = "source";    break;
                case "RulesPart":              readTool = "get_rules_part";     resultKey = "rules";     break;
                case "EventsPart":             readTool = "get_events_part";    resultKey = "events";    break;
                case "VariablesPart":          readTool = "get_variables_part"; resultKey = "variables"; break;
                case "ServiceGroupSourcePart": readTool = "get_source_part";    resultKey = "source";    break;
                default: return string.Empty;
            }

            try
            {
                var result = _tools.Invoke(readTool, new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }, session);

                if (!result.Success || result.Data == null) return string.Empty;

                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return jObj[resultKey]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExecutionEngine] No se pudo leer '{partName}' de '{objType}:{objName}': {ex.Message}");
                return string.Empty;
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
