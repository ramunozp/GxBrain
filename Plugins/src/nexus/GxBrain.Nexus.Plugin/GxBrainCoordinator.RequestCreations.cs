using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Nexus.Plugin
{
    // Lo creado en el pedido en curso: completar esos objetos (en la misma fase o en una posterior) no
    // abre diff, que queda para lo que existía antes del pedido.
    public partial class GxBrainCoordinator
    {
        private readonly CreatedObjectsRegistry _createdInRequest = new CreatedObjectsRegistry();

        private bool RequiresDiff(System.Collections.Generic.List<ToolCallEntry> actions)
            => _createdInRequest.RequiresDiff(actions);

        // get_context con newRequest=true: un pedido nuevo vacía lo creado en el anterior, salvo con fases activas.
        private void OnContextNewRequest(bool newRequest)
        {
            var phasesActive = _phaseOrch != null && _phaseOrch.IsActive;
            switch (NewRequestPolicy.Apply(_createdInRequest, newRequest, phasesActive))
            {
                case NewRequestResult.Cleared:
                    Log.Info("[GxBrain] get_context newRequest=true: se vació lo creado en el pedido anterior.");
                    break;
                case NewRequestResult.IgnoredPhasesActive:
                    Log.Info("[GxBrain] get_context newRequest=true ignorado: hay un plan de fases activo.");
                    break;
            }
        }

        private ExecuteResult ExecuteAndTrack(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            System.Threading.Interlocked.Increment(ref _applyRunning);
            try
            {
                var exec = ExecuteWithPerf(actions);
                if (exec.Success) _createdInRequest.Record(actions, exec.ResultData);
                return exec;
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref _applyRunning);
                SyncReadOnlyAfterOperation(); // solo lectura pedido durante la operación: rige desde aquí
            }
        }
    }
}
