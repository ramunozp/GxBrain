using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Lista los controles GeneXus soportados (vocabulario para armar pantallas).</summary>
    public class ListControlsTool : KbToolBase
    {
        public override string Name => "list_controls";
        public override string Description =>
            "Lista los controles GeneXus disponibles para WebForms: nombre, elemento GxMultiForm y clases aplicables. " +
            "Vocabulario que el LLM usa para construir/estilar pantallas.";
        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
            try
            {
                var controls = ControlCatalog.Controls
                    .Select(c => new { c.Name, c.FormElement, classes = c.ApplicableClasses, c.Confirmed })
                    .ToList();
                return ToolResult.Ok(new { count = controls.Count, controls });
            }
            catch (Exception ex) { Log.Error("Error en list_controls.", ex); throw; }
        }
    }
}
