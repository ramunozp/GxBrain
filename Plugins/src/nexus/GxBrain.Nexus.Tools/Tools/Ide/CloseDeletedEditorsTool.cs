using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Ide
{
    public class CloseDeletedEditorsTool : KbToolBase
    {
        public override string Name => "close_deleted_editors";

        // No modifica la KB (solo el IDE): se ejecuta directo, sin aprobación de plan.
        public override bool RequiresDiffApproval => false;

        public override string Description =>
            "Cierra, sin guardar, todas las pestañas del IDE de GeneXus cuyo objeto ya no existe en la KB " +
            "(restos de objetos borrados o temporales). No modifica la KB ni toca las pestañas de objetos " +
            "existentes o nuevos sin guardar. Retorna las pestañas cerradas.";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            var closed = DocumentTabCloser.CloseDeleted();
            return ToolResult.Ok(new { count = closed.Count, closed });
        }
    }
}
