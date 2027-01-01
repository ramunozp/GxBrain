using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;

namespace GxBrain.Sentinel.Execution
{
    // Medición de tiempos ([Perf]) y conteo de invocaciones de tools del DryRun.
    public partial class DryRunEngine
    {
        /// <summary>Envuelve las tools para contar las invocaciones hechas por cada hilo.</summary>
        private sealed class CountingToolsWrapper : IGxToolsWrapper
        {
            private readonly IGxToolsWrapper _inner;
            private readonly ThreadLocal<int> _calls = new ThreadLocal<int>();

            public CountingToolsWrapper(IGxToolsWrapper inner) { _inner = inner; }

            public int Calls => _calls.Value;

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                _calls.Value++;
                return _inner.Invoke(toolName, parameters, session);
            }

            public IEnumerable<string> GetAvailableToolNames() => _inner.GetAvailableToolNames();
            public IEnumerable<ToolSchema> GetToolSchemas() => _inner.GetToolSchemas();
            public bool IsWriteTool(string toolName) => _inner.IsWriteTool(toolName);
            public IKbTool GetTool(string toolName) => _inner.GetTool(toolName);
        }

        /// <summary>Cronómetro de una validación: registra cada pasada y sus invocaciones.</summary>
        private sealed class PassTimer
        {
            private readonly CountingToolsWrapper _tools;
            private readonly Stopwatch _total = Stopwatch.StartNew();
            private readonly Stopwatch _pass = Stopwatch.StartNew();
            private readonly int _startCalls;
            private int _passCalls;

            public PassTimer(CountingToolsWrapper tools)
            {
                _tools = tools;
                _startCalls = _passCalls = tools.Calls;
            }

            public void Lap(string pass)
            {
                Log.Info($"[Perf] dryrun pass={pass} ms={_pass.ElapsedMilliseconds} invocations={_tools.Calls - _passCalls}");
                _passCalls = _tools.Calls;
                _pass.Restart();
            }

            public void Total()
                => Log.Info($"[Perf] dryrun pass=total ms={_total.ElapsedMilliseconds} invocations={_tools.Calls - _startCalls}");
        }
    }
}
