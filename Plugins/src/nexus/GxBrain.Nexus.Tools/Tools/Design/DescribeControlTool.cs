using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Detalle de un control GeneXus: elemento GxMultiForm, atributos clave, clases y ejemplo.</summary>
    public class DescribeControlTool : KbToolBase
    {
        public override string Name => "describe_control";
        public override string Description =>
            "Devuelve cómo usar un control GeneXus en un WebForm: elemento GxMultiForm, atributos clave, " +
            "clases aplicables y un ejemplo de markup.";
        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("controlName", "string", "Nombre del control (ej: Grid, Attribute/Variable, Button/Action, Table)"));

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
            string name = GetString(p, "controlName");
            try
            {
                var c = ControlCatalog.Controls.FirstOrDefault(x =>
                    string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    x.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
                if (c == null)
                    return ToolResult.Fail($"Control '{name}' no encontrado. Usa list_controls.");
                return ToolResult.Ok(new
                {
                    c.Name, c.FormElement, c.KeyAttributes,
                    applicableClasses = c.ApplicableClasses,
                    c.Example, c.Confirmed, c.Source
                });
            }
            catch (Exception ex) { Log.Error($"Error en describe_control '{name}'.", ex); throw; }
        }
    }
}
