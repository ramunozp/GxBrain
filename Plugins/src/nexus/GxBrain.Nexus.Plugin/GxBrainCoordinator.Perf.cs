using System;
using System.Collections.Generic;
using System.Diagnostics;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp.Execution;

namespace GxBrain.Nexus.Plugin
{
    // Medición de tiempos ([Perf]) del flujo validate_plan / apply_plan.
    public partial class GxBrainCoordinator
    {
        private static void LogPerf(string operation, string stage, Stopwatch sw)
            => Log.Info($"[Perf] {operation} stage={stage} ms={sw.ElapsedMilliseconds}");

        private ExecuteResult ExecuteWithPerf(List<ToolCallEntry> actions)
        {
            var sw = Stopwatch.StartNew();
            try { return _execEngine.Execute(_session, actions); }
            finally { LogPerf("apply_plan", "execute", sw); }
        }

        // Tareas posteriores a una ejecución exitosa, con el tiempo de cada una.
        private void RunPostApply(List<ToolCallEntry> actions)
        {
            InvalidateAgentPlanHashes(actions);
            var sw = Stopwatch.StartNew();
            TryOpenAffectedObjects(actions);
            LogPerf("apply_plan", "open-objects", sw);
            sw.Restart();
            TriggerAgentsForAppliedActions(actions);
            LogPerf("apply_plan", "agents-trigger", sw);
        }
    }
}
