using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    public class GetDesignClassTool : KbToolBase
    {
        public override string Name => "get_design_class";
        public override string Description => "Detalle (rol, uso, CSS, variantes) de una clase de un diseño.";
        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name", "string", "Nombre del diseño"),
            Required("className", "string", "Nombre de la clase (ej: Button)"));

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
            string name = GetString(p, "name");
            string className = GetString(p, "className");
            try
            {
                var m = DesignStore.Load(name);
                if (m == null) return ToolResult.Fail($"Diseño '{name}' no encontrado.");
                var c = m.Classes.FirstOrDefault(x => string.Equals(x.Name, className, StringComparison.OrdinalIgnoreCase));
                if (c == null) return ToolResult.Fail($"Clase '{className}' no existe en '{name}'. Usa describe_design.");
                return ToolResult.Ok(new { c.Name, c.ControlType, c.Role, c.Usage, c.CssPreview, c.Variants });
            }
            catch (Exception ex) { Log.Error($"Error en get_design_class '{name}/{className}'.", ex); throw; }
        }
    }
}
