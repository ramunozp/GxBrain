using System;
using System.Collections.Generic;
using System.Threading;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.RollbackProbe;
using GxBrain.Nexus.Tools.Tools.Validation.Rollback;

namespace GxBrain.Nexus.Plugin
{
    // Validación con «probar y deshacer»: elige el motor (interruptor) y pone el aviso.
    public partial class GxBrainCoordinator
    {
        private RollbackPlanValidator _rollbackValidator;

        // null = validar con temporales.
        private DryRunResult ValidateWithRollback(SessionContext session, IList<ToolCallEntry> actions,
            CancellationToken cancellationToken)
        {
            if (!ValidationSwitch.IsOn(session)) return null;
            if (_rollbackValidator == null)
                _rollbackValidator = new RollbackPlanValidator(name => _toolsWrapper.GetTool(name));

            DryRunResult result = null;
            Exception failure = null;
            var done = RunOnUiThreadAndWait(() =>
            {
                try
                {
                    var kb = UIServices.KB?.CurrentKB;
                    if (kb == null) throw new ValidationBlockedException("No hay KB activa en el IDE de GeneXus.");
                    using (var notice = new ValidationNotice(FindLiveUiForm()))
                        result = _rollbackValidator.Validate(new SdkValidationHost(kb, session, ExecuteProbePlan), actions,
                            IsAgentReadOnly(), cancellationToken, notice.Progress);
                }
                catch (Exception ex)
                {
                    Log.Warn("[validacion-deshacer] " + ex.Message);
                    failure = ex;
                }
                return GxBrain.Core.Models.ToolResult.Ok(null);
            });
            if (failure is OperationCanceledException || failure is ValidationBlockedException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            if (failure != null) throw new ValidationBlockedException("No se pudo validar el plan: " + failure.Message);
            if (!done.Success) throw new ValidationBlockedException(done.Error);
            return result;
        }
    }
}
