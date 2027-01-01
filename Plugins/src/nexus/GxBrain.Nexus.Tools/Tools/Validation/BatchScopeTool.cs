using System.Collections.Generic;
using Artech.Architecture.Common.Events;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>TOOL INTERNA: abre una operación por lotes del SDK; el llamador la cierra con Dispose.</summary>
    public class BatchScopeTool : KbToolBase
    {
        public override string Name => DryRunSupport.BatchScope;
        public override bool RequiresDiffApproval => false;
        public override string Description => "INTERNA. Operación por lotes para la validación con temporales.";
        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            var model = GetCurrentModel();
            return model == null
                ? ToolResult.Fail("No hay KB activa en el IDE de GeneXus.")
                : ToolResult.Ok(BatchOperationManager.ScopedBatchOperation(model));
        }
    }
}
