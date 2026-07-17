using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    public class ListDesignsTool : KbToolBase
    {
        public override string Name => "list_designs";
        public override string Description => "Lista los diseños (DSO) importados: nombre, source y nº de clases.";
        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
            try
            {
                var designs = DesignStore.LoadAll()
                    .Select(m => new { name = m.Name, source = m.Source, classCount = m.Classes.Count })
                    .ToList();
                return ToolResult.Ok(new { count = designs.Count, designs });
            }
            catch (Exception ex) { Log.Error("Error en list_designs.", ex); throw; }
        }
    }
}
