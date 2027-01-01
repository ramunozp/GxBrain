using System.Diagnostics;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Base
{
    /// <summary>Mide y registra ([Perf]) cuánto tarda cada paso de una tool.</summary>
    internal sealed class PerfSteps
    {
        private readonly GxLogger _log;
        private readonly string _tool;
        private readonly string _target;
        private readonly Stopwatch _watch = Stopwatch.StartNew();

        public PerfSteps(GxLogger log, string tool, string target)
        {
            _log = log;
            _tool = tool;
            _target = target;
        }

        public void Lap(string step)
        {
            _log.Info($"[Perf] tool={_tool} step={step} target={_target} ms={_watch.ElapsedMilliseconds}");
            _watch.Restart();
        }
    }
}
