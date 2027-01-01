using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.RollbackProbe;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Nexus.Tools.Tools.Validation.Rollback;

namespace GxBrain.Nexus.Plugin
{
    // probe_rollback: tool interna (no se publica); necesita el hilo de la interfaz del coordinador.
    public partial class GxBrainCoordinator
    {
        private ToolRegistry WithRollbackProbe(ToolRegistry registry)
        {
            registry.RegisterInternal(new ProbeRollbackTool(registry.Get, RunOnUiThreadAndWait, ExecuteProbePlan));
            return registry;
        }

        // Mismo motor que apply_plan. RollbackManager propio: lo que la prueba deshace con la transacción no
        // debe quedar en el historial de deshacer de las fases.
        private ExecuteResult ExecuteProbePlan(SessionContext session, IList<ToolCallEntry> actions, Func<string> blockReason)
        {
            _rollbackProbeRunning = true;
            try { return RunProbePlan(session, actions, blockReason); }
            finally { _rollbackProbeRunning = false; }
        }

        private volatile bool _rollbackProbeRunning;

        internal bool IsRollbackProbeRunning => _rollbackProbeRunning;

        private ExecuteResult RunProbePlan(SessionContext session, IList<ToolCallEntry> actions, Func<string> blockReason)
            => new ExecutionEngine(new GuardedToolsWrapper(_toolsWrapper, blockReason), new RollbackManager(),
                    () => IsSessionAllowed(), () => Thread.CurrentThread.ManagedThreadId == GxBrainPackage.UiThreadId)
                { CallerUndoes = true }
                .Execute(session, actions);

        // Espera el resultado: el bloque entero (foto, transacción, deshacer) corre sin soltar el hilo.
        // Nunca a la vez que otra escritura de GxBrain (aplicar, o deshacer fases desde otro hilo): deshacer recarga
        // el árbol y GeneXus todavía tendría avisos pendientes sobre nodos que ya no existen.
        private ToolResult RunOnUiThreadAndWait(Func<ToolResult> work)
        {
            bool onUi = Thread.CurrentThread.ManagedThreadId == GxBrainPackage.UiThreadId;
            bool taken = false;
            try
            {
                // El hilo de la interfaz no puede esperar: quien escribe lo necesita libre.
                Monitor.TryEnter(_phaseRollback.SyncRoot, onUi ? TimeSpan.Zero : OtherWriteWait, ref taken);
                if (!taken)
                {
                    Log.Warn("[probe_rollback] Hay otra escritura o reversión en curso: no se empieza.");
                    return ToolResult.Fail("Hay otra escritura o reversión en curso en la KB. Reintenta cuando termine.");
                }
                return onUi ? work() : SendToUi(work);
            }
            finally
            {
                if (taken) Monitor.Exit(_phaseRollback.SyncRoot);
            }
        }

        private static readonly TimeSpan OtherWriteWait = TimeSpan.FromMinutes(2);

        private ToolResult SendToUi(Func<ToolResult> work)
        {
            var ui = GxBrainPackage.UiSyncContext;
            if (ui == null)
            {
                Log.Warn("[probe_rollback] Sin contexto del hilo de la interfaz: no se ejecuta.");
                return ToolResult.Fail("No se puede ejecutar en el hilo de la interfaz de GeneXus.");
            }
            // Deja pasar antes los avisos que la escritura anterior dejó en cola.
            ui.Send(_ => { }, null);
            ToolResult result = null;
            ExceptionDispatchInfo failure = null;
            ui.Send(_ =>
            {
                try { result = work(); }
                catch (Exception ex)
                {
                    Log.Error("[probe_rollback] Falló en el hilo de la interfaz.", ex);
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
            }, null);
            failure?.Throw();
            return result;
        }
    }
}
