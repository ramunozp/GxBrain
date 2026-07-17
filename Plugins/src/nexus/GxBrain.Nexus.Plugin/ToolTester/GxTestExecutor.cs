using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.ToolTester.TestData;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    public class GxTestExecutor
    {
        private static readonly GxLogger Log = GxLogger.For<GxTestExecutor>();

        public event Action<GxTestPhase, int, int> OnPhaseProgress;
        public event Action<GxTestResult> OnResult;
        public event Action<GxTestReport> OnComplete;
        public event Action<string> OnLog;

        private readonly ToolRegistry _registry;
        private readonly SessionContext _session;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        public GxTestReport Report => _report;
        private GxTestReport _report;
        private int _currentStep;
        private int _totalSteps;
        private string _runLabel = "ALL";

        public GxTestExecutor(string kbPath, string connectionString,
            string environmentPath = null)
        {
            _registry = new ToolRegistry();
            _session = new SessionContext(kbPath, connectionString, environmentPath);
            _report = new GxTestReport
            {
                KbPath = kbPath,
                StartTime = DateTime.Now
            };
            // Re-apuntar el NLog al environment ACTIVO en vivo (en cada run), así el log y el
            // reporte van siempre a la misma carpeta dinámica — consistente entre KBs/ambientes.
            ReinitLogToActiveEnv();
        }

        // Resuelve el dir del environment activo (mismo criterio que ResolveReportDir) y re-configura
        // el target NLog ahí. Evita que el log quede en un ambiente stale distinto al del reporte.
        private static void ReinitLogToActiveEnv()
        {
            try
            {
                var kb = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB;
                var targetPath = kb?.DesignModel?.Environment?.TargetModel?.TargetPath;
                if (kb == null || string.IsNullOrEmpty(targetPath)) return;
                var envDir = System.IO.Path.IsPathRooted(targetPath)
                    ? targetPath
                    : System.IO.Path.Combine(kb.Location ?? string.Empty, targetPath);
                GxBrain.Logging.NLogConfigurator.InitializeForKb(envDir);
            }
            catch (Exception ex) { Log.Warn("ReinitLogToActiveEnv: " + ex.Message); }
        }

        public void Cancel() => _cts.Cancel();

        public void RunAll()
        {
            _runLabel = "ALL";
            try
            {
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Eliminando objetos de prueba previos...");
                CleanupComplex();  // complejos primero (referencian GxTest_Transaction via FK/BC)
                RunCleanup();
                PhaseCreate();
                PhaseRead();
                PhaseModify();
                PhaseComplex();    // "Todo" incluye COMPLEX: requiere All creado + Transaction como BC (de Modify)
                PhaseSummary();
            }
            catch (OperationCanceledException) { Log.Warn("Test execution cancelled by user."); }
            finally { _report.EndTime = DateTime.Now; OnComplete?.Invoke(_report); }
        }

        public void RunCreate()
        {
            _runLabel = "CREATE";
            try
            {
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Eliminando objetos de prueba previos...");
                CleanupComplex();  // complejos primero (referencian GxTest_Transaction via FK/BC)
                RunCleanup();
                PhaseCreate();
                PhaseSummary();
            }
            catch (OperationCanceledException) { Log.Warn("Create cancelled by user."); }
            finally { _report.EndTime = DateTime.Now; OnComplete?.Invoke(_report); }
        }

        public void RunRead()
        {
            _runLabel = "READ";
            try   { PhaseRead();   PhaseSummary(); }
            catch (OperationCanceledException) { Log.Warn("Read cancelled by user."); }
            finally { _report.EndTime = DateTime.Now; OnComplete?.Invoke(_report); }
        }

        public void RunModify()
        {
            _runLabel = "MODIFY";
            try   { PhaseModify(); PhaseSummary(); }
            catch (OperationCanceledException) { Log.Warn("Modify cancelled by user."); }
            finally { _report.EndTime = DateTime.Now; OnComplete?.Invoke(_report); }
        }

        public void RunComplex()
        {
            _runLabel = "COMPLEX";
            try
            {
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Eliminando objetos complejos previos...");
                CleanupComplex();
                PhaseComplex();
            }
            catch (OperationCanceledException) { Log.Warn("Complex cancelled by user."); }
            catch (Exception ex)
            {
                Log.Error("RunComplex error.", ex);
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] ERROR en fase Complex: {ex.Message}");
            }
            finally
            {
                _report.EndTime = DateTime.Now;
                PhaseSummary();
                OnComplete?.Invoke(_report);
            }
        }

        // Ejecuta una sola tool con args dados; útil para diagnóstico individual.
        public void RunSingle(string toolName, Dictionary<string, object> args = null,
            GxTestPhase phase = GxTestPhase.Read, string objectName = null, string objectType = null)
        {
            _runLabel = $"SINGLE:{toolName}";
            try
            {
                var op = new ToolOperation
                {
                    ToolName   = toolName,
                    ObjectName = objectName,
                    ObjectType = objectType,
                    Phase      = phase,
                    Args       = args ?? new Dictionary<string, object>()
                };
                _totalSteps  = 1;
                _currentStep = 1;
                OnPhaseProgress?.Invoke(phase, 1, 1);
                ExecuteToolOperation(op);
                PhaseSummary();
            }
            catch (OperationCanceledException) { Log.Warn($"Single '{toolName}' cancelled."); }
            finally { _report.EndTime = DateTime.Now; OnComplete?.Invoke(_report); }
        }

        // ── FASE 1: CREATE ────────────────────────────────────────────────────

        private void PhaseCreate()
        {
            Log.Info("=== FASE 1: CREATE ===");
            OnPhaseProgress?.Invoke(GxTestPhase.Create, 0, GxTestObjects.All.Count);

            var toolsToRun = GxTestObjects.All
                .Select(obj => new ToolOperation
                {
                    ToolName   = "create_object",
                    ObjectName = obj.Name,
                    ObjectType = obj.Type,
                    Phase      = GxTestPhase.Create,
                    Args       = new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "description", obj.Description }
                    }
                }).ToList();

            _totalSteps = toolsToRun.Count;
            _currentStep = 0;

            foreach (var op in toolsToRun)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Create, _currentStep, _totalSteps);

                var start = DateTime.Now;
                var prueba = FormatPrueba(op.Args);
                var tool   = _registry.Get(op.ToolName);
                if (tool == null)
                {
                    RecordResult(GxTestResult.Fail(op.ToolName, op.Phase,
                        $"Tool '{op.ToolName}' no encontrada en registry", op.ObjectName, op.ObjectType, prueba));
                    continue;
                }

                try
                {
                    var toolResult = tool.Execute(_session, op.Args);
                    var success    = toolResult.Success && toolResult.Data != null;
                    var result     = success
                        ? GxTestResult.Ok(op.ToolName, op.Phase, op.ObjectName, op.ObjectType, toolResult.Data, prueba)
                        : GxTestResult.Fail(op.ToolName, op.Phase,
                            toolResult.Error ?? "create_object retornó null data", op.ObjectName, op.ObjectType, prueba);
                    result.StartTime = start;
                    result.EndTime   = DateTime.Now;
                    RecordResult(result);
                    if (success)
                        _report.CreatedObjects.Add($"{op.ObjectName} ({op.ObjectType})");
                }
                catch (Exception ex)
                {
                    Log.Error($"Excepcion en create_object({op.ObjectName}/{op.ObjectType})", ex);
                    RecordResult(Failed(op.ToolName, op.Phase, ex.Message, op.ObjectName, op.ObjectType, start, prueba));
                }
            }
        }

        // ── FASE 2: READ ──────────────────────────────────────────────────────

        private void PhaseRead()
        {
            Log.Info("=== FASE 2: READ ===");
            var ops = GetReadOperations();
            _totalSteps = ops.Count;
            _currentStep = 0;
            foreach (var op in ops)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Read, _currentStep, _totalSteps);
                ExecuteToolOperation(op);
            }
        }

        private List<ToolOperation> GetReadOperations()
        {
            var ops = new List<ToolOperation>();

            // ── IDE tools (no requieren objeto) ──────────────────────────────
            ops.Add(ReadOp("get_kb_info",           null, null, new Dictionary<string, object>()));
            ops.Add(ReadOp("get_active_environment", null, null, new Dictionary<string, object>()));
            ops.Add(ReadOp("list_open_objects",      null, null, new Dictionary<string, object>()));

            // ── list_objects_by_type por tipos representativos ────────────────
            foreach (var tipo in new[] { "Procedure", "Transaction", "SDT", "Domain" })
            {
                ops.Add(ReadOp("list_objects_by_type", null, tipo, new Dictionary<string, object>
                {
                    { "objectType", tipo },
                    { "maxResults", 10 }
                }));
            }

            // ── search_kb_objects ─────────────────────────────────────────────
            ops.Add(ReadOp("search_kb_objects", null, null, new Dictionary<string, object>
            {
                { "nameFilter", GxTestObjects.Prefix }
            }));

            // ── Por cada objeto de prueba ─────────────────────────────────────
            foreach (var obj in GxTestObjects.All)
            {
                // check_object_exists
                ops.Add(ReadOp("check_object_exists", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_object_type — solo nombre, sin tipo
                ops.Add(ReadOp("get_object_type", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name }
                }));

                // get_available_parts
                ops.Add(ReadOp("get_available_parts", null, obj.Type, new Dictionary<string, object>
                {
                    { "objectType", obj.Type }
                }));

                // get_object_context (con tipo)
                ops.Add(ReadOp("get_object_context", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_object_properties
                ops.Add(ReadOp("get_object_properties", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_source_part
                switch (obj.Type)
                {
                    case "Procedure":
                    case "DataProvider":
                    case "Report":
                    case "MasterPage":
                    case "BC":
                    case "DataView":
                        ops.Add(ReadOp("get_source_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        // get_part_content genérico (SourcePart)
                        ops.Add(ReadOp("get_part_content", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "partName", "SourcePart" }
                        }));
                        break;
                }

                // get_rules_part
                switch (obj.Type)
                {
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                    case "DataSelector":
                    case "URLRewrite":
                        ops.Add(ReadOp("get_rules_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        // get_part_content genérico (RulesPart)
                        ops.Add(ReadOp("get_part_content", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "partName", "RulesPart" }
                        }));
                        break;
                }

                // get_events_part
                switch (obj.Type)
                {
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                        ops.Add(ReadOp("get_events_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        break;
                }

                // get_variables_part (DataSelector excluido: VariablesPart no disponible en U14)
                switch (obj.Type)
                {
                    case "Procedure":
                    case "DataProvider":
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                    case "MasterPage":
                    case "BC":
                        ops.Add(ReadOp("get_variables_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        break;
                }

                // Transaction-specific
                if (obj.Type == "Transaction" || obj.Type == "BC")
                {
                    ops.Add(ReadOp("get_transaction_attributes", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type }
                    }));
                    ops.Add(ReadOp("get_transaction_levels", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type }
                    }));
                    ops.Add(ReadOp("table_manage_index", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "action", "list" }
                    }));
                }

                // SDT
                if (obj.Type == "SDT")
                {
                    ops.Add(ReadOp("get_sdt_structure", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                    ops.Add(ReadOp("get_sdt_items", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                }

                // Domain
                if (obj.Type == "Domain")
                {
                    ops.Add(ReadOp("get_domain_values", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                }
            }

            return ops;
        }

        // ── FASE 3: MODIFY ────────────────────────────────────────────────────

        private void PhaseModify()
        {
            Log.Info("=== FASE 3: MODIFY ===");
            var ops = GetModifyOperations();
            _totalSteps = ops.Count + 2;  // +2: cadena get_object_history → get_object_version
            _currentStep = 0;
            foreach (var op in ops)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);
                ExecuteToolOperation(op);
            }

            if (!_cts.Token.IsCancellationRequested)
                RunHistoryAndVersionChain();
        }

        // get_object_history + get_object_version no se pueden expresar como ops estáticas:
        // get_object_version requiere un versionId real obtenido de get_object_history.
        private void RunHistoryAndVersionChain()
        {
            const string objName = "GxTest_Procedure";
            const string objType = "Procedure";

            // 1) get_object_history
            var histArgs   = new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType } };
            var histPrueba = FormatPrueba(histArgs);
            var histStart  = DateTime.Now;
            object histData = null;

            _currentStep++;
            OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);
            var histTool = _registry.Get("get_object_history");
            if (histTool == null)
            {
                RecordResult(Failed("get_object_history", GxTestPhase.Modify, "Tool no registrada", objName, objType, histStart, histPrueba));
            }
            else
            {
                try
                {
                    var hr = histTool.Execute(_session, histArgs);
                    histData = hr.Data;
                    var r = hr.Success
                        ? GxTestResult.Ok("get_object_history", GxTestPhase.Modify, objName, objType, hr.Data, histPrueba)
                        : GxTestResult.Fail("get_object_history", GxTestPhase.Modify, hr.Error ?? "Error desconocido", objName, objType, histPrueba);
                    r.StartTime = histStart; r.EndTime = DateTime.Now;
                    RecordResult(r);
                }
                catch (Exception ex)
                {
                    Log.Error("Error en get_object_history (cadena).", ex);
                    RecordResult(Failed("get_object_history", GxTestPhase.Modify, ex.Message, objName, objType, histStart, histPrueba));
                }
            }

            // 2) get_object_version (con versionId real del historial, si lo hay)
            int? versionId = ExtractFirstVersionId(histData);
            var verStart   = DateTime.Now;
            _currentStep++;
            OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);

            if (versionId == null)
            {
                // KB de dev sin historial UDM → no hay versión que recuperar. No es fallo de la tool:
                // se registra OK informativo para que quede visible que la tool fue contemplada.
                var skip = GxTestResult.Ok("get_object_version", GxTestPhase.Modify, objName, objType,
                    new { skipped = true, reason = "Sin versiones en el historial UDM (get_object_history sin entradas)." },
                    "objectName=GxTest_Procedure (sin versionId disponible)");
                skip.StartTime = verStart; skip.EndTime = DateTime.Now;
                RecordResult(skip);
                return;
            }

            var verArgs   = new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType }, { "versionId", versionId.Value } };
            var verPrueba = FormatPrueba(verArgs);
            var verTool   = _registry.Get("get_object_version");
            try
            {
                var vr = verTool.Execute(_session, verArgs);
                var r = vr.Success
                    ? GxTestResult.Ok("get_object_version", GxTestPhase.Modify, objName, objType, vr.Data, verPrueba)
                    : GxTestResult.Fail("get_object_version", GxTestPhase.Modify, vr.Error ?? "Error desconocido", objName, objType, verPrueba);
                r.StartTime = verStart; r.EndTime = DateTime.Now;
                RecordResult(r);
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_object_version (cadena).", ex);
                RecordResult(Failed("get_object_version", GxTestPhase.Modify, ex.Message, objName, objType, verStart, verPrueba));
            }
        }

        // Reflexión best-effort sobre el objeto anónimo Data de get_object_history → primer versionId.
        private static int? ExtractFirstVersionId(object data)
        {
            if (data == null) return null;
            try
            {
                var histProp = data.GetType().GetProperty("history");
                if (!(histProp?.GetValue(data) is System.Collections.IEnumerable list)) return null;
                foreach (var item in list)
                {
                    var vProp = item?.GetType().GetProperty("versionId");
                    var val   = vProp?.GetValue(item);
                    if (val is int iv) return iv;
                    if (val != null && int.TryParse(val.ToString(), out var pv)) return pv;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"ExtractFirstVersionId: no se pudo leer versionId del historial: {ex.Message}");
            }
            return null;
        }

        private List<ToolOperation> GetModifyOperations()
        {
            var ops = new List<ToolOperation>();

            // PRIMERO: agregar TestItemGxtt al SDT para que esté disponible cuando
            // Procedure/DataProvider/Transaction/WebPanel validen su código.
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestItemGxtt" }, { "dataType", "varchar" }, { "length", 100 }, { "isCollection", false } }));
            // SDT con varios tipos + una colección (sub-estructura SDT anidada requiere tool nueva)
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestNumGxtt" }, { "dataType", "Numeric" }, { "length", 8 }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestFechaGxtt" }, { "dataType", "Date" }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestListaGxtt" }, { "dataType", "VarChar" }, { "length", 50 }, { "isCollection", true } }));

            // ── Procedure: variables, rules, source real ─────────────────────────
            ops.Add(ModifyOp("update_object_property", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "propertyName", "Description" }, { "propertyValue", "Modificado por GxToolTester" } }));
            // #19: marcar como main program (objeto main)
            ops.Add(ModifyOp("update_object_property", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "propertyName", "isMain" }, { "propertyValue", "true" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // Prueba prioritaria: crear variables built-in Messages/Message (sin usarlas en código)
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "rule", "parm(in:&TestVarGxtt, out:&MiSdt);" } }));
            // Código real: ForEach sobre GxTest_Transaction + patrón Messages canónico (usa &Messages/&MsgItem)
            ops.Add(ModifyOp("set_part_content", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "partName", "SourcePart" },
                    { "content",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros en GxTest_Transaction'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'Registros procesados correctamente'") +
                        "endif\r\n"
                    }
                }));

            // ── DataProvider: DPL real con DataSelector ──────────────────────────
            ops.Add(ModifyOp("add_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_rule", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "rule", "parm(in:&TestVarGxtt);" } }));
            // Output obligatorio (secuencia canónica del skill) — debe ir ANTES del source.
            ops.Add(ModifyOp("update_object_property", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "propertyName", "Output" }, { "propertyValue", "GxTest_SDT" } }));
            // Navegación real: SDT From Transaction where { elem = attr } (Output ya seteado a GxTest_SDT)
            ops.Add(ModifyOp("set_part_content", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "partName", "SourcePart" },
                    { "content",
                        "GxTest_SDT From GxTest_Transaction\r\n" +
                        "where GxTest_TransactionId > 0\r\n" +
                        "{\r\n" +
                        "    TestItemGxtt = Trim(GxTest_TransactionId.ToString())\r\n" +
                        "}\r\n"
                    }
                }));

            // ── Transaction: atributo, vars primitivas, rules idiomáticas, evento Start ─
            // Idiomas de Transaction: validación con rules (error/default), no SDT/Messages/ForEach.
            ops.Add(ModifyOp("add_transaction_attribute", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "attributeName", "TestAttGxtt" }, { "dataType", "VarChar" }, { "length", 50 }, { "isNullable", true }, { "description", "Atributo de prueba GxToolTester" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Rules idiomáticas: error de validación + default
            ops.Add(ModifyOp("add_rule", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "rule", "error('TestAttGxtt es requerido') if TestAttGxtt.IsEmpty();" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "rule", "default(TestAttGxtt, 'Sin asignar');" } }));
            // Event Start: inicialización mínima (solo primitiva)
            ops.Add(ModifyOp("add_event", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n" }
                }));
            ops.Add(ModifyOp("update_object_property", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "propertyName", "idISBUSINESSCOMPONENT" }, { "propertyValue", "true" } }));

            // ── WebPanel: vars (incl. Messages/Message solo creadas) + evento Start mínimo ─
            ops.Add(ModifyOp("add_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // Prueba prioritaria: crear variables built-in Messages/Message (sin usarlas)
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "rule", "parm(in:&TestVarGxtt);" } }));
            // Event Start: inicialización
            ops.Add(ModifyOp("add_event", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n&Messages.Clear()\r\n" }
                }));
            // Event Load: ForEach sobre GxTest_Transaction + patrón Messages real
            ops.Add(ModifyOp("add_event", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "eventName", "Load" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros en GxTest_Transaction'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'WebPanel cargo registros'") +
                        "endif\r\n"
                    }
                }));

            // ── DataSelector: solo move ──────────────────────────────────────────
            // #26 (condiciones) requiere tool nueva sobre DataSelectorStructurePart — no es RulesPart.
            ops.Add(ModifyOp("move_object_to_folder", "GxTest_DataSelector", "DataSelector",
                new Dictionary<string, object> { { "objectName", "GxTest_DataSelector" }, { "objectType", "DataSelector" }, { "targetFolder", GxTestObjects.FolderName } }));

            // ── Domain: rename y rename back ─────────────────────────────────────
            ops.Add(ModifyOp("rename_object", "GxTest_Domain", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_Domain" }, { "objectType", "Domain" }, { "newObjectName", "GxTest_DomainRen" } }));
            ops.Add(ModifyOp("check_object_exists", "GxTest_DomainRen", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_DomainRen" }, { "objectType", "Domain" } }));
            ops.Add(ModifyOp("rename_object", "GxTest_DomainRen", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_DomainRen" }, { "objectType", "Domain" }, { "newObjectName", "GxTest_Domain" } }));

            // ── update_variable: cambio de tipo por objeto ───────────────────────
            ops.Add(ModifyOp("update_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "TestVarGxtt" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("update_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "TestVarGxtt" }, { "dataType", "Date" } }));
            ops.Add(ModifyOp("update_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "TestVarGxtt" }, { "dataType", "DateTime" } }));
            ops.Add(ModifyOp("update_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "TestVarGxtt" }, { "dataType", "Boolean" } }));

            // ── API Object: variables (incl. Messages/Message) + mapeo de servicio real ─
            ops.Add(ModifyOp("update_object_property", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "propertyName", "Description" }, { "propertyValue", "API Object modificado por GxToolTester" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            // Prueba prioritaria: crear variables built-in Messages/Message
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            // &MiSdt (GxTest_SDT) para mapear el out del Procedure
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // TestVarGxtt → Numeric para coincidir con el parm in de GxTest_Procedure
            ops.Add(ModifyOp("update_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "TestVarGxtt" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Service Source: mapea un servicio al Procedure implementador (parm in:&TestVarGxtt, out:&MiSdt)
            ops.Add(ModifyOp("set_part_content", "GxTest_ApiObject", "API",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "partName", "ServiceGroupSourcePart" },
                    { "content",
                        "GxTest_ApiObject{\r\n" +
                        "    Procesar(in:&TestVarGxtt, out:&MiSdt) => GxTest_Procedure(&TestVarGxtt, &MiSdt);\r\n" +
                        "}\r\n"
                    }
                }));

            // ── ExternalObject: agregar métodos externos (EXOStructure.ExternalMethods) ─
            ops.Add(ModifyOp("add_external_method", "GxTest_ExternalObject", "ExternalObject",
                new Dictionary<string, object> { { "objectName", "GxTest_ExternalObject" }, { "methodName", "Procesar" }, { "returnType", "VarChar" }, { "length", 100 } }));
            ops.Add(ModifyOp("add_external_method", "GxTest_ExternalObject", "ExternalObject",
                new Dictionary<string, object> { { "objectName", "GxTest_ExternalObject" }, { "methodName", "Contar" }, { "returnType", "Numeric" }, { "length", 4 } }));

            // #26 DataSelector: condición real (no RulesPart → DataSelectorStructurePart.Root)
            ops.Add(ModifyOp("add_dataselector_condition", "GxTest_DataSelector", "DataSelector",
                new Dictionary<string, object> { { "objectName", "GxTest_DataSelector" }, { "condition", "GxTest_TransactionId > 0" }, { "definedByAttribute", "GxTest_TransactionId" } }));
            // #20 Menu: opción apuntando a GxTest_WebPanel
            ops.Add(ModifyOp("add_menu_option", "GxTest_Menu", "Menu",
                new Dictionary<string, object> { { "objectName", "GxTest_Menu" }, { "description", "Ir a WebPanel" }, { "targetObject", "GxTest_WebPanel" }, { "targetType", "WebPanel" }, { "callType", "Call" } }));
            // #23 Theme: CSS rico (varias clases → colores, regiones=padding/margin/border, imágenes=url, estilos)
            ops.Add(ModifyOp("add_theme_style", "GxTest_Theme", "Theme",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Theme" },
                    { "css",
                        ".GxTestButton { color: #FFFFFF; background-color: #0078D7; padding: 8px 16px; font-weight: bold; border-radius: 4px; }\r\n" +
                        ".GxTestLabel { color: #333333; font-size: 14px; }\r\n" +
                        ".GxTestPanel { background-color: #F0F0F0; margin: 10px; padding: 12px; border: 1px solid #CCCCCC; }\r\n" +
                        ".GxTestImage { background-image: url(gxtest.png); width: 48px; height: 48px; }" }
                }));
            // #23 Theme: base CSS = Bootstrap V5 (DSO real). Clave WBP/Theme prop "ThemeBaseCssLibrary", valor "idBootstrap5"
            ops.Add(ModifyOp("update_object_property", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "objectType", "Theme" }, { "propertyName", "ThemeBaseCssLibrary" }, { "propertyValue", "idBootstrap5" } }));
            // #23 Theme: colores de paleta (ThemeColorsPart.PaletteColors)
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestPrimary" }, { "colorHex", "#0078D7" } }));
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestSecondary" }, { "colorHex", "#F0A030" } }));
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestAccent" }, { "colorHex", "#107C10" } }));
            // #15 URLRewrite: regla "friendly => objeto" (UrlRewriteSourcePart.Source)
            ops.Add(ModifyOp("add_urlrewrite_rule", "GxTest_URLRewrite", "URLRewrite",
                new Dictionary<string, object> { { "objectName", "GxTest_URLRewrite" }, { "friendlyName", "GxTestRw" }, { "targetObject", "GxTest_WebPanel" } }));
            // #22 UserControl: Properties XML con el schema real <Content>/<Object>/<Group>/<Prop>
            // (tomado de los PropertiesDefinition reales en C:\GeneXus\18\UserControls\*).
            ops.Add(ModifyOp("set_usercontrol_source", "GxTest_UserControl", "UserControl",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_UserControl" },
                    { "propertiesXml",
                        "<?xml version=\"1.0\"?>\r\n" +
                        "<Content>\r\n" +
                        "  <Object id=\"GxTest_UserControl\">\r\n" +
                        "    <Group>\r\n" +
                        "      <Name>General</Name>\r\n" +
                        "      <Type>Main</Type>\r\n" +
                        "      <Childs>\r\n" +
                        "        <Prop>\r\n" +
                        "          <Id>Caption</Id>\r\n" +
                        "          <Name>Caption</Name>\r\n" +
                        "          <Type>String</Type>\r\n" +
                        "          <Default></Default>\r\n" +
                        "          <Metadata></Metadata>\r\n" +
                        "        </Prop>\r\n" +
                        "      </Childs>\r\n" +
                        "    </Group>\r\n" +
                        "  </Object>\r\n" +
                        "</Content>\r\n" }
                }));

            // ── Objetos sin partes de código ─────────────────────────────────────
            foreach (var objDef in new[]
            {
                ("GxTest_Theme",          "Theme"),
                ("GxTest_Menu",           "Menu"),
                ("GxTest_ExternalObject", "ExternalObject"),
                ("GxTest_UserControl",    "UserControl"),
                ("GxTest_Folder",         "Folder"),
                ("GxTest_Module",         "Module"),
                (GxTestObjects.FolderName, "Folder"),
            })
            {
                ops.Add(ModifyOp("update_object_property", objDef.Item1, objDef.Item2,
                    new Dictionary<string, object>
                    {
                        { "objectName",    objDef.Item1 },
                        { "objectType",    objDef.Item2 },
                        { "propertyName",  "Description" },
                        { "propertyValue", $"{objDef.Item2} modificado por GxToolTester" }
                    }));
            }

            // ── Cobertura de tools que faltaban en el suite (que "Todo" corra TODAS) ─
            // open_kb_objects: abre en el editor los objetos de prueba
            ops.Add(ModifyOp("open_kb_objects", null, null,
                new Dictionary<string, object> { { "nameFilter", "GxTest_Procedure" }, { "objectType", "Procedure" } }));
            // validate_part_syntax: valida un snippet contra el contexto de un objeto
            ops.Add(ModifyOp("validate_part_syntax", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "code", "&Contador = 0\r\n" } }));
            // create_datastore: Data Store MySQL en el environment activo (idempotente).
            // Conexión (server/db/user/pass) no settable vía SDK — se documenta en el resultado.
            ops.Add(ModifyOp("create_datastore", null, null,
                new Dictionary<string, object>
                {
                    { "name", GxTestObjects.DataStoreName }, { "serverName", "localhost" },
                    { "databaseName", "prueba" }, { "userId", "rmunoz" },
                    { "userPassword", "123456" }, { "port", "3306" }
                }));

            return ops;
        }

        // ── CLEANUP: eliminar objetos de prueba (se llama al cerrar la ventana) ─

        public void RunCleanup()
        {
            Log.Info("=== CLEANUP: eliminando objetos de prueba ===");
            try
            {
                var model = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null)
                {
                    Log.Warn("Cleanup: no hay KB activa.");
                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Cleanup: no hay KB activa.");
                    return;
                }

                // Eliminar también los atributos creados por Transaction ('{name}Id')
                var attrsToDelete = new List<string>();
                foreach (var obj in GxTestObjects.All)
                {
                    if (obj.Type == "Transaction")
                        attrsToDelete.Add(obj.Name + "Id");
                }

                // Eliminar objetos en orden inverso. Varias pasadas para respetar dependencias:
                // un objeto referenciado (ej. SDT con Output de DataProvider o vars &MiSdt) no se
                // puede borrar hasta que caigan sus referenciadores. Reintenta hasta que una pasada
                // no borre nada más (máx 3).
                var deleteTool = _registry.Get("delete_object");
                if (deleteTool != null)
                {
                    var pending = GxTestObjects.All.AsEnumerable().Reverse().ToList();
                    for (int pass = 1; pass <= 3 && pending.Count > 0; pass++)
                    {
                        var stillPending = new List<GxTestObjectDefinition>();
                        foreach (var obj in pending)
                        {
                            try
                            {
                                var result = deleteTool.Execute(_session, new Dictionary<string, object>
                                {
                                    { "objectName", obj.Name },
                                    { "objectType", obj.Type },
                                    { "confirm",    true }
                                });
                                if (result.Success)
                                {
                                    Log.Info($"Cleanup delete {obj.Type}:{obj.Name} → OK (pasada {pass})");
                                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: {obj.Type}:{obj.Name}");
                                }
                                else
                                {
                                    // Puede fallar por referencias aún vivas → reintentar en la próxima pasada
                                    stillPending.Add(obj);
                                    Log.Info($"Cleanup delete {obj.Type}:{obj.Name} → {result.Error} (reintenta pasada {pass + 1})");
                                }
                            }
                            catch (Exception ex)
                            {
                                stillPending.Add(obj);
                                Log.Warn($"Cleanup error al eliminar {obj.Type}:{obj.Name}: {ex.Message}");
                            }
                        }
                        // Si una pasada no borró nada, no tiene sentido seguir reintentando
                        if (stillPending.Count == pending.Count) break;
                        pending = stillPending;
                    }
                }

                // Eliminar atributos globales creados para Transactions
                foreach (var attrName in attrsToDelete)
                {
                    try
                    {
                        var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                            .FirstOrDefault(a => string.Equals(a.Name, attrName,
                                System.StringComparison.OrdinalIgnoreCase));
                        if (attr != null)
                        {
                            attr.Delete();
                            Log.Info($"Cleanup delete Attribute:{attrName} → OK");
                            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: Attribute:{attrName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Cleanup error al eliminar Attribute:{attrName}: {ex.Message}");
                    }
                }

                // ColorPalette creado por add_theme_color (no está en All; el Theme ya cayó arriba)
                try
                {
                    var palTool = _registry.Get("delete_object");
                    palTool?.Execute(_session, new Dictionary<string, object>
                    {
                        { "objectName", GxTestObjects.Prefix + "ThemePalette" },
                        { "objectType", "ColorPalette" },
                        { "confirm",    true }
                    });
                }
                catch (Exception ex) { Log.Warn($"Cleanup ColorPalette: {ex.Message}"); }

                // Data Store de prueba (environment-level, no está en GxTestObjects.All)
                CleanupDataStore();

                Log.Info("=== CLEANUP completado ===");
            }
            catch (Exception ex)
            {
                Log.Error("Error en RunCleanup.", ex);
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Error en cleanup: {ex.Message}");
            }
        }

        // Elimina el Data Store de prueba del environment. Un Data Store es una DataStoreCategory
        // (KBObject); se borra con Category.Delete(). No tocar el datastore Default.
        private void CleanupDataStore()
        {
            try
            {
                var kb       = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB;
                var gxModel  = kb?.DesignModel?.Environment?.TargetModel?.GetAs<Artech.Genexus.Common.GxModel>();
                var envModel = gxModel?.Model;
                if (envModel == null) return;

                var dsPart = envModel.Parts.Get<Artech.Genexus.Common.ModelParts.DataStoresPart>();
                var ds     = dsPart?.GetDataStore(GxTestObjects.DataStoreName);
                if (ds?.Category == null) return;

                if (ds.Category.IsDefault)
                {
                    Log.Warn($"Cleanup datastore '{GxTestObjects.DataStoreName}': es el Default, no se borra.");
                    return;
                }

                ds.Category.Delete();
                Log.Info($"Cleanup datastore '{GxTestObjects.DataStoreName}' → OK");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: DataStore:{GxTestObjects.DataStoreName}");
            }
            catch (Exception ex)
            {
                Log.Warn($"Cleanup error al eliminar DataStore '{GxTestObjects.DataStoreName}': {ex.Message}");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   No se pudo eliminar DataStore: {ex.Message}");
            }
        }

        // ── FASE 4: SUMMARY ───────────────────────────────────────────────────

        private void PhaseSummary()
        {
            Log.Info("=== FASE 4: SUMMARY ===");
            _report.EndTime = DateTime.Now;
            _report.RunLabel = _runLabel;
            OnPhaseProgress?.Invoke(GxTestPhase.Summary, 1, 1);
            var summary = _report.GenerateSummary();
            var fullLog = _report.GenerateFullLog();
            Log.Info(fullLog);
            OnLog?.Invoke(summary);
            SaveOkReport();
        }

        private void SaveOkReport()
        {
            try
            {
                var dir = ResolveReportDir();
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Guardando reporte en: {dir}");
                var path = _report.SaveFullReport(dir);
                Log.Info($"Reporte guardado: {path}");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Reporte guardado: {path}");
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo guardar el reporte: {ex.Message}");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] ERROR al guardar reporte: {ex.Message}");
            }
        }

        private string ResolveReportDir()
        {
            // Prioridad 1 (SIEMPRE EN VIVO): environment activo del IDE → {TargetPath}/web/GxBrain/logs.
            // No cachear: si la KB/ambiente cambió, debe reflejarse. El path del session puede ser stale.
            try
            {
                var kb = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB;
                if (kb != null)
                {
                    var targetPath = kb.DesignModel?.Environment?.TargetModel?.TargetPath;
                    if (!string.IsNullOrEmpty(targetPath))
                    {
                        // TargetPath puede ser absoluto o relativo a kb.Location.
                        var envDir = System.IO.Path.IsPathRooted(targetPath)
                            ? targetPath
                            : System.IO.Path.Combine(kb.Location ?? string.Empty, targetPath);
                        return System.IO.Path.Combine(envDir, "web", "GxBrain", "logs");
                    }
                    if (!string.IsNullOrEmpty(kb.Location))
                        return System.IO.Path.Combine(kb.Location, "GxBrain", "logs");
                }
            }
            catch (Exception ex) { Log.Warn("ResolveReportDir UIServices error: " + ex.Message); }

            // Fallbacks del session (solo si no hay KB activa)
            if (!string.IsNullOrEmpty(_session.EnvironmentPath) &&
                System.IO.Path.IsPathRooted(_session.EnvironmentPath))
                return System.IO.Path.Combine(_session.EnvironmentPath, "web", "GxBrain", "logs");
            if (!string.IsNullOrEmpty(_session.KbPath) &&
                System.IO.Path.IsPathRooted(_session.KbPath))
                return System.IO.Path.Combine(_session.KbPath, "GxBrain", "logs");

            // Fallback final: temp
            return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GxBrain", "logs");
        }

        // ── Ejecución genérica de una operación ───────────────────────────────

        private void ExecuteToolOperation(ToolOperation op)
        {
            var start  = DateTime.Now;
            var prueba = FormatPrueba(op.Args);
            var tool   = _registry.Get(op.ToolName);

            if (tool == null)
            {
                RecordResult(Failed(op.ToolName, op.Phase,
                    $"Tool '{op.ToolName}' no encontrada en registry", op.ObjectName, op.ObjectType, start, prueba));
                return;
            }

            try
            {
                var toolResult = tool.Execute(_session, op.Args);
                var result     = toolResult.Success
                    ? GxTestResult.Ok(op.ToolName, op.Phase, op.ObjectName, op.ObjectType, toolResult.Data, prueba)
                    : GxTestResult.Fail(op.ToolName, op.Phase, toolResult.Error ?? "Error desconocido", op.ObjectName, op.ObjectType, prueba);
                result.StartTime = start;
                result.EndTime   = DateTime.Now;
                RecordResult(result);

                // En runs de una sola tool, volcar el Data del resultado al log (las tools de
                // consulta como list_designs/describe_* devuelven su info ahí, no en la línea corta).
                if (_runLabel != null && _runLabel.StartsWith("SINGLE") && toolResult.Success && toolResult.Data != null)
                {
                    OnLog?.Invoke($"   → Data: {toolResult.Data}");
                    DumpSingleResultToFile(op, toolResult.Data);
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Excepcion en {op.ToolName}({op.ObjectName}/{op.ObjectType})", ex);
                RecordResult(Failed(op.ToolName, op.Phase, ex.Message, op.ObjectName, op.ObjectType, start, prueba));
            }
        }

        private void RecordResult(GxTestResult result)
        {
            _report.AddResult(result);
            OnResult?.Invoke(result);
            OnLog?.Invoke(result.ToLogLine());
        }

        /// <summary>
        /// Borra los objetos del importador (DSO_*, *_Home + master/sidebar) para reimportar otra
        /// plantilla. Lo usa el botón "borrar" del panel.
        /// </summary>
        public void CleanupImported(bool includeMaster = true)
        {
            var tool = _registry.Get("cleanup_design");
            if (tool == null) { OnLog?.Invoke("cleanup_design no registrada."); return; }
            try
            {
                var res = tool.Execute(_session, new Dictionary<string, object> { { "includeMaster", includeMaster } });
                OnLog?.Invoke(res.Success ? $"   → cleanup_design: {res.Data}" : $"   → cleanup_design ERROR: {res.Error}");
            }
            catch (Exception ex) { OnLog?.Invoke($"cleanup_design excepción: {ex.Message}"); Log.Error("CleanupImported", ex); }
        }

        /// <summary>
        /// Vuelca el Data de una tool individual a archivos fijos para inspección externa
        /// (ej. get_part_content sobre 'home' → el source del WebForm). Escribe en la carpeta del
        /// plugin y en %TEMP%, sobreescribiendo en cada run.
        /// </summary>
        private void DumpSingleResultToFile(ToolOperation op, object data)
        {
            try
            {
                var header = $"# Dump SINGLE {op.ToolName}  ({(op.Args != null ? FormatPrueba(op.Args) : "")})\n" +
                             $"# {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\n";
                // JSON indentado: serializa objetos anidados (tokens/steps/notes) en vez de ToString
                // (que solo muestra el nombre del tipo). Así el dump es legible para diagnóstico.
                string content;
                try { content = Newtonsoft.Json.JsonConvert.SerializeObject(data, Newtonsoft.Json.Formatting.Indented); }
                catch { content = data?.ToString() ?? "(null)"; }
                var body = header + content;
                var targets = new System.Collections.Generic.List<string>();
                var pluginDir = System.IO.Path.GetDirectoryName(typeof(GxTestExecutor).Assembly.Location);
                if (!string.IsNullOrEmpty(pluginDir))
                    targets.Add(System.IO.Path.Combine(pluginDir, "gxbrain_dump.md"));
                targets.Add(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gxbrain_dump.md"));
                foreach (var path in targets)
                {
                    try { System.IO.File.WriteAllText(path, body); OnLog?.Invoke($"   → Dump escrito en: {path}"); }
                    catch (Exception exW) { Log.Warn($"No se pudo escribir dump en '{path}': {exW.Message}"); }
                }
            }
            catch (Exception ex) { Log.Warn($"DumpSingleResultToFile falló: {ex.Message}"); }
        }

        private static string FormatPrueba(Dictionary<string, object> args)
        {
            if (args == null || args.Count == 0) return null;
            var parts = new System.Collections.Generic.List<string>();
            foreach (var kv in args)
            {
                var val = kv.Value?.ToString() ?? "null";
                parts.Add($"{kv.Key}={val}");
            }
            return string.Join(", ", parts);
        }

        // ── Helpers de construcción de operaciones ────────────────────────────

        private static ToolOperation ReadOp(string tool, string objName, string objType,
            Dictionary<string, object> args)
            => new ToolOperation
            {
                ToolName   = tool,
                ObjectName = objName,
                ObjectType = objType,
                Phase      = GxTestPhase.Read,
                Args       = args
            };

        private static ToolOperation ModifyOp(string tool, string objName, string objType,
            Dictionary<string, object> args)
            => new ToolOperation
            {
                ToolName   = tool,
                ObjectName = objName,
                ObjectType = objType,
                Phase      = GxTestPhase.Modify,
                Args       = args
            };

        private static GxTestResult Failed(string tool, GxTestPhase phase, string error,
            string objName, string objType, DateTime start, string prueba = null)
        {
            var r = GxTestResult.Fail(tool, phase, error, objName, objType, prueba);
            r.StartTime = start;
            r.EndTime   = DateTime.Now;
            return r;
        }

        // ── FASE COMPLEX ──────────────────────────────────────────────────────
        // Crea objetos complejos y ejercita todas las capacidades de cada tipo:
        // variables primitivas + SDT + Domain + Attribute, ForEach, DataSelector,
        // DataProvider call, rules complejas (error/msg/default), events múltiples.

        private void PhaseComplex()
        {
            Log.Info("=== FASE COMPLEX ===");
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: creando objetos complejos ===");

            // Paso 1: Crear los objetos — trackear cuáles tuvieron éxito
            var createOps = GxTestObjects.Complex
                .Select(obj => new ToolOperation
                {
                    ToolName   = "create_object",
                    ObjectName = obj.Name,
                    ObjectType = obj.Type,
                    Phase      = GxTestPhase.Complex,
                    Args       = new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "description", obj.Description }
                    }
                }).ToList();

            _totalSteps  = createOps.Count + GetComplexModifyOperations().Count;
            _currentStep = 0;

            // Registro de objetos creados exitosamente — garantía de orden
            var createdOk = new System.Collections.Generic.HashSet<string>(
                System.StringComparer.OrdinalIgnoreCase);

            foreach (var op in createOps)
            {
                if (_cts.Token.IsCancellationRequested) return;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Complex, _currentStep, _totalSteps);
                var start  = DateTime.Now;
                var prueba = FormatPrueba(op.Args);
                var tool   = _registry.Get(op.ToolName);
                if (tool == null)
                {
                    RecordResult(Failed(op.ToolName, GxTestPhase.Complex,
                        $"Tool '{op.ToolName}' no encontrada", op.ObjectName, op.ObjectType, start, prueba));
                    continue;
                }
                try
                {
                    var r = tool.Execute(_session, op.Args);
                    RecordResult(r.Success
                        ? GxTestResult.Ok(op.ToolName, GxTestPhase.Complex, op.ObjectName, op.ObjectType, r.Data, prueba)
                        : GxTestResult.Fail(op.ToolName, GxTestPhase.Complex,
                            r.Error ?? "create null data", op.ObjectName, op.ObjectType, prueba));
                    if (r.Success)
                    {
                        _report.CreatedObjects.Add($"{op.ObjectName} ({op.ObjectType}) [complex]");
                        createdOk.Add(op.ObjectName);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"Complex create {op.ObjectName}", ex);
                    RecordResult(Failed(op.ToolName, GxTestPhase.Complex, ex.Message, op.ObjectName, op.ObjectType, start, prueba));
                }
            }

            // Paso 2: Operaciones de modificación — skip automático si create falló
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: operaciones de escritura ===");
            foreach (var op in GetComplexModifyOperations())
            {
                if (_cts.Token.IsCancellationRequested) return;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Complex, _currentStep, _totalSteps);

                // Garantía de orden: no ejecutar sobre objeto cuyo create falló
                if (op.ObjectName != null && !createdOk.Contains(op.ObjectName))
                {
                    var msg = $"SKIP {op.ToolName}({op.ObjectName}) — create_object falló, operación omitida.";
                    Log.Warn(msg);
                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
                    continue;
                }

                ExecuteToolOperation(op);
            }

            // NO se hace cleanup al final: los objetos complejos quedan en la KB para inspección.
            // El cleanup corre al INICIO de RunComplex (elimina los de la corrida anterior).
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: objetos creados quedan en la KB para revisión ===");
        }

        private List<ToolOperation> GetComplexModifyOperations()
        {
            var ops = new List<ToolOperation>();

            // ── GxTest_PrcComplex: Procedure con todas las variantes ──────────

            // Variables primitivas
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Nombre" }, { "dataType", "VarChar" }, { "length", 100 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Fecha" }, { "dataType", "Date" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "FechaHora" }, { "dataType", "DateTime" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Activo" }, { "dataType", "Boolean" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "UniqueId" }, { "dataType", "GUID" } }));

            // Variable basada en Domain de prueba
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "ValDomain" }, { "basedOnDomain", "GxTest_Domain" } }));

            // Variable basada en SDT de la KB (GxTest_SDT)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));

            // Variables built-in Messages/Message (con módulo GeneXus.Common)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            // #27: variable de tipo Business Component (GxTest_Transaction es BC desde la fase ALL)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "BcTrn" }, { "sdtName", "GxTest_Transaction" }, { "isCollection", false } }));

            // Procedure implementador: in:&Filtro, out:&Messages (lo usa también el API complejo)
            ops.Add(ComplexOp("add_rule", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "rule", "parm(in:&Filtro, out:&Messages);" } }));

            // Código real: ForEach sobre GxTest_Transaction + patrón Messages canónico (new()/MessageTypes/Add)
            ops.Add(ComplexOp("set_part_content", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_PrcComplex" },
                    { "objectType", "Procedure" },
                    { "partName",   "SourcePart" },
                    { "content",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    Where GxTest_TransactionId > &Filtro\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros para el filtro indicado'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'Se procesaron los registros encontrados'") +
                        "endif\r\n" +
                        "\r\n" +
                        "// Uso de Business Component (GxTest_Transaction es BC)\r\n" +
                        "&BcTrn = new()\r\n" +
                        "&BcTrn.GxTest_TransactionId = &Filtro\r\n" +
                        "if &BcTrn.Load()\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "endif\r\n"
                    }
                }));

            // ── GxTest_WbpComplex: WebPanel que llama al Procedure complejo ──────

            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Filtro Numeric para coincidir con el parm in:&Filtro de GxTest_PrcComplex
            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Activo" }, { "dataType", "Boolean" } }));

            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));

            // Event Start: inicialización de estado
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "Start" },
                    { "eventCode",
                        "&Contador = 0\r\n" +
                        "&Activo   = true\r\n" +
                        "&Messages.Clear()\r\n"
                    }
                }));

            // Event Load: delega la lógica al Procedure complejo (coherencia entre objetos)
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "Load" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "GxTest_PrcComplex(&Filtro, &Messages)\r\n" +
                        "&Contador = &Messages.Count\r\n"
                    }
                }));

            // Event BuscarClick: validación de entrada con patrón Messages canónico
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "BuscarClick" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "if &Filtro <= 0\r\n" +
                        MsgBlock(1, "Error", "'El filtro debe ser mayor a cero'") +
                        "else\r\n" +
                        "    GxTest_PrcComplex(&Filtro, &Messages)\r\n" +
                        "endif\r\n"
                    }
                }));

            ops.Add(ComplexOp("add_rule", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "rule", "parm(in:&Filtro);" } }));
            // Aplicar el DSO/Theme GxTest_Theme al WebPanel (propiedad WBP.Theme = "Theme")
            ops.Add(ComplexOp("update_object_property", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "propertyName", "Theme" }, { "propertyValue", "GxTest_Theme" } }));
            // Diseño que USA el DSO: form con un textblock que referencia la clase del Theme (GxTestButton)
            ops.Add(ComplexOp("set_webform_content", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" },
                    { "content",
                        "<GxMultiForm rootId=\"1\" version=\"html:15.0.0;layout:17.11.0\">" +
                        "<Form id=\"1\" type=\"layout\"><detail><layout>" +
                        "<table controlName=\"GxTestTable\" tableType=\"Responsive\" responsiveSizes=\"[]\">" +
                        "<row><cell><textblock controlName=\"GxTestText\" class=\"GxTestButton\" caption=\"GxBrain DSO Test\" /></cell></row>" +
                        "</table></layout></detail></Form></GxMultiForm>" }
                }));

            // ── GxTest_TrnComplex: Transaction con atributos multi-tipo ─────

            // Atributos de distintos tipos
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCId" }, { "dataType", "Numeric" }, { "length", 4 }, { "isNullable", false }, { "description", "Clave primaria" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCNombre" }, { "dataType", "VarChar" }, { "length", 100 }, { "isNullable", true }, { "description", "Nombre" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCFecha" }, { "dataType", "Date" }, { "isNullable", true }, { "description", "Fecha" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCActivo" }, { "dataType", "Boolean" }, { "isNullable", true }, { "description", "Activo" } }));
            // FK: agregar el PK de GxTest_Transaction (atributo ya existente) → relación 1:N entre Trns
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "GxTest_TransactionId" }, { "isNullable", true }, { "description", "FK a GxTest_Transaction" } }));

            // #13: sub-nivel (relación 1:N) con atributo clave propio
            ops.Add(ComplexOp("add_transaction_level", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "levelName", "Detalle" }, { "keyAttributeName", "TrnCDetId" }, { "dataType", "Numeric" }, { "length", 4 }, { "description", "Clave del sub-nivel Detalle" } }));

            // Variable primitiva (la Transaction valida con rules, no con SDT/Messages)
            ops.Add(ComplexOp("add_variable", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));

            // Rules idiomáticas: error, default, noaccept
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "error('Nombre es requerido') if TrnCNombre.IsEmpty();" } }));
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "default(TrnCActivo, true);" } }));
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "noaccept(TrnCId);" } }));

            // Event Start: inicialización mínima (solo primitiva)
            ops.Add(ComplexOp("add_event", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n" }
                }));

            // Event After Trn: mensaje informativo (idioma de Transaction)
            ops.Add(ComplexOp("add_event", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "eventName", "After Trn" },
                    { "eventCode", "msg('Transaccion procesada: ' + Trim(TrnCNombre))\r\n" }
                }));

            // Activar como Business Component
            ops.Add(ComplexOp("update_object_property", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "propertyName", "idISBUSINESSCOMPONENT" }, { "propertyValue", "true" } }));

            // ── GxTest_DpComplex: DataProvider con Output a SDT + navegación de Transaction ─
            ops.Add(ComplexOp("add_variable", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_rule", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "rule", "parm(in:&Filtro);" } }));
            // Output obligatorio (secuencia canónica del skill) — ANTES del source
            ops.Add(ComplexOp("update_object_property", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "propertyName", "Output" }, { "propertyValue", "GxTest_SDT" } }));
            // Sintaxis Group real: SDT From Transaction where { elem = attr }
            ops.Add(ComplexOp("set_part_content", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_DpComplex" },
                    { "objectType", "DataProvider" },
                    { "partName",   "SourcePart" },
                    { "content",
                        "GxTest_SDT From GxTest_Transaction\r\n" +
                        "where GxTest_TransactionId > &Filtro\r\n" +
                        "{\r\n" +
                        "    TestItemGxtt = Trim(GxTest_TransactionId.ToString())\r\n" +
                        "}\r\n"
                    }
                }));

            // ── GxTest_ApiComplex: Service Source mapea un servicio al Procedure implementador ─
            ops.Add(ComplexOp("add_variable", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            // Mapeo de servicio (idioma de API): Servicio(in,out) => Proc(); — sin queries directas
            ops.Add(ComplexOp("set_part_content", "GxTest_ApiComplex", "API",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiComplex" },
                    { "objectType", "API" },
                    { "partName",   "ServiceGroupSourcePart" },
                    { "content",
                        "GxTest_ApiComplex{\r\n" +
                        "    Procesar(in:&Filtro, out:&Messages) => GxTest_PrcComplex(&Filtro, &Messages);\r\n" +
                        "}\r\n"
                    }
                }));

            // ── Cobertura amplia de tools sobre los objetos complejos (lectura/nav/sdt/trn) ─
            // Lectura de Parts
            ops.Add(ComplexOp("get_variables_part", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_source_part", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_rules_part", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("get_events_part", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" } }));
            ops.Add(ComplexOp("get_source_part", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" } }));
            ops.Add(ComplexOp("get_part_content", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "partName", "SourcePart" } }));
            // Navegación / contexto
            ops.Add(ComplexOp("get_object_context", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_object_properties", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("check_object_exists", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" } }));
            ops.Add(ComplexOp("get_object_type", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" } }));
            // Transaction-specific
            ops.Add(ComplexOp("get_transaction_attributes", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("get_transaction_levels", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            // #25: crear un índice real sobre TrnCNombre (table_manage_index create ya implementado)
            ops.Add(ComplexOp("table_manage_index", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "action", "create" }, { "indexName", "IGXTESTTRNCNOMBRE" }, { "columns", "TrnCNombre" }, { "isUnique", false } }));
            ops.Add(ComplexOp("table_manage_index", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "action", "list" } }));
            // Tools globales / sobre objetos de All → ObjectName=null para no ser saltadas por el gate
            ops.Add(ComplexOp("get_available_parts", null, "DataProvider",
                new Dictionary<string, object> { { "objectType", "DataProvider" } }));
            ops.Add(ComplexOp("search_kb_objects", null, null,
                new Dictionary<string, object> { { "nameFilter", "GxTest_" } }));
            ops.Add(ComplexOp("list_objects_by_type", null, null,
                new Dictionary<string, object> { { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_sdt_structure", null, "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" } }));
            ops.Add(ComplexOp("get_sdt_items", null, "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" } }));
            ops.Add(ComplexOp("get_domain_values", null, "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_Domain" } }));

            // ── Edición adicional: update_variable, rename (+ back), move ──────────
            ops.Add(ComplexOp("update_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 8 } }));
            // rename DpComplex → ...Ren → back (rename-back con ObjectName=null para evitar el gate)
            ops.Add(ComplexOp("rename_object", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "newObjectName", "GxTest_DpComplexRen" } }));
            ops.Add(ComplexOp("rename_object", null, "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplexRen" }, { "objectType", "DataProvider" }, { "newObjectName", "GxTest_DpComplex" } }));
            ops.Add(ComplexOp("move_object_to_folder", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "targetFolder", GxTestObjects.FolderName } }));

            // ── XPZ: cobertura completa (export specs + por-tipo, read full + filtrado, ─
            //    import full + filtrado, refs, open). Paths terminan en _<14 dígitos> para
            //    que el tool NO agregue timestamp (ApplyTimestamp respeta ese sufijo) y así
            //    poder encadenar read/import/open sobre el mismo archivo.
            string tmp     = System.IO.Path.GetTempPath();
            string xpzAll  = System.IO.Path.Combine(tmp, "gxtest_cpx_all_00000000000001.xpz");
            string xpzProc = System.IO.Path.Combine(tmp, "gxtest_cpx_proc_00000000000002.xpz");
            string xpzRefs = System.IO.Path.Combine(tmp, "gxtest_cpx_refs_00000000000003.xpz");

            // 1) Export mezclado (objectSpecs) de los 5 objetos complejos
            ops.Add(ComplexOp("export_objects_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectSpecs", "GxTest_PrcComplex:Procedure,GxTest_WbpComplex:WebPanel,GxTest_TrnComplex:Transaction,GxTest_DpComplex:DataProvider,GxTest_ApiComplex:API" },
                    { "filePath", xpzAll }
                }));
            // 2) Lectura del XPZ exportado
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll } }));
            // 3) Abrir en el editor los objetos del XPZ que existen en la KB
            ops.Add(ComplexOp("open_xpz_objects", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll } }));
            // 4) Import con overwrite (los objetos ya existen → se sobreescriben)
            ops.Add(ComplexOp("import_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll }, { "overwrite", true } }));

            // 5) Export FILTRADO por tipo (solo el Procedure)
            ops.Add(ComplexOp("export_objects_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectType", "Procedure" }, { "objectNames", "GxTest_PrcComplex" },
                    { "filePath", xpzProc }
                }));
            // 6) Lectura filtrada (solo el Procedure)
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzProc } }));
            // 7) Import filtrado con overwrite
            ops.Add(ComplexOp("import_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzProc }, { "overwrite", true } }));

            // 8) Export de referencias (API + lo que llama → GxTest_PrcComplex)
            ops.Add(ComplexOp("export_refs_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" },
                    { "direction", "calls" }, { "filePath", xpzRefs }
                }));
            // 9) Lectura del XPZ de referencias
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzRefs } }));

            return ops;
        }

        // Patrón canónico de Messages: new() → Id → Type → Description → Add().
        // descExpr es una expresión GeneXus (literal entre comillas o concatenación).
        private static string MsgBlock(int id, string msgType, string descExpr)
            => "&MsgItem = new()\r\n" +
               $"&MsgItem.Id          = !\"MSG-{id}\"\r\n" +
               $"&MsgItem.Type        = MessageTypes.{msgType}\r\n" +
               $"&MsgItem.Description = {descExpr}\r\n" +
               "&Messages.Add(&MsgItem)\r\n";

        public void CleanupComplex()
        {
            Log.Info("=== CLEANUP COMPLEX ===");
            try
            {
                foreach (var obj in GxTestObjects.Complex.AsEnumerable().Reverse())
                {
                    try
                    {
                        var tool = _registry.Get("delete_object");
                        if (tool == null) continue;
                        var result = tool.Execute(_session, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "confirm",    true }
                        });
                        Log.Info($"CleanupComplex delete {obj.Type}:{obj.Name} → {(result.Success ? "OK" : result.Error)}");
                        if (result.Success)
                            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado complex: {obj.Type}:{obj.Name}");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"CleanupComplex error al eliminar {obj.Type}:{obj.Name}: {ex.Message}");
                    }
                }

                // Eliminar atributos globales derivados de Transactions complejas
                // (GeneXus crea automáticamente {TransactionName}Id al crear Transaction)
                var model = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB?.DesignModel;
                if (model != null)
                {
                    var transactionAttrs = GxTestObjects.Complex
                        .Where(o => o.Type == "Transaction")
                        .Select(o => o.Name + "Id")
                        .ToList();

                    foreach (var attrName in transactionAttrs)
                    {
                        try
                        {
                            var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                                .FirstOrDefault(a => string.Equals(a.Name, attrName,
                                    System.StringComparison.OrdinalIgnoreCase));
                            if (attr != null)
                            {
                                attr.Delete();
                                Log.Info($"CleanupComplex delete Attribute:{attrName} → OK");
                                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: Attribute:{attrName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warn($"CleanupComplex error al eliminar Attribute:{attrName}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Error en CleanupComplex.", ex);
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Error en cleanup complex: {ex.Message}");
            }
        }

        private static ToolOperation ComplexOp(string tool, string objName, string objType,
            Dictionary<string, object> args)
            => new ToolOperation
            {
                ToolName   = tool,
                ObjectName = objName,
                ObjectType = objType,
                Phase      = GxTestPhase.Complex,
                Args       = args
            };

        // ── Clase interna de operación ────────────────────────────────────────

        private class ToolOperation
        {
            public string ToolName   { get; set; }
            public string ObjectName { get; set; }
            public string ObjectType { get; set; }
            public Dictionary<string, object> Args { get; set; }
            public GxTestPhase Phase { get; set; } = GxTestPhase.Read;
        }
    }
}
