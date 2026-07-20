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
    public partial class GxTestExecutor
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
