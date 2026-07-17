using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    public class DescribeDesignTool : KbToolBase
    {
        public override string Name => "describe_design";
        public override string Description => "Devuelve el manifiesto de un diseño: tokens + clases (control, rol, uso, variantes).";
        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name", "string", "Nombre del diseño (ej: DSO_TailAdmin)"));

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
            string name = GetString(p, "name");
            try
            {
                var m = DesignStore.Load(name);
                if (m == null) return ToolResult.Fail($"Diseño '{name}' no encontrado. Usá list_designs.");
                return ToolResult.Ok(new { m.Name, m.Source, m.BaseStyle, m.Tokens, m.Classes });
            }
            catch (Exception ex) { Log.Error($"Error en describe_design '{name}'.", ex); throw; }
        }
    }
}
