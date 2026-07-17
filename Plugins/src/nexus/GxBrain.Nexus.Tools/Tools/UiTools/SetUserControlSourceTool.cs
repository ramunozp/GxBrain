using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #22 — Setea el contenido de un UserControl: Screen Template
    /// (UserControlScreenTemplatePart.Source) y/o Properties XML
    /// (UserControlPropertiesPart.Source). Ambos son strings settables.
    /// </summary>
    public class SetUserControlSourceTool : KbToolBase
    {
        public override string Name => "set_usercontrol_source";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "UserControl" };

        public override string Description =>
            "Setea el Screen Template y/o el Properties XML de un UserControl " +
            "(UserControlScreenTemplatePart.Source / UserControlPropertiesPart.Source).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",     "string", "Nombre del UserControl"),
            Optional("screenTemplate", "string", "Contenido del Screen Template (HTML/handlebars)"),
            Optional("propertiesXml",  "string", "Contenido del Properties (XML de definición)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name     = GetString(parameters, "objectName");
            string template  = GetString(parameters, "screenTemplate");
            string propsXml  = GetString(parameters, "propertiesXml");

            if (string.IsNullOrWhiteSpace(template) && string.IsNullOrWhiteSpace(propsXml))
                return ToolResult.Fail("Proveer al menos 'screenTemplate' o 'propertiesXml'.");

            Log.Info($"[Sesión {session.SessionId}] set_usercontrol_source '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, "UserControl");
                if (obj == null)
                    return ToolResult.Fail($"UserControl '{name}' no encontrado en la KB.");

                bool tplSet = false, propsSet = false;

                if (!string.IsNullOrWhiteSpace(template))
                {
                    var tplPart = obj.Parts.Get<UserControlScreenTemplatePart>();
                    if (tplPart == null)
                        return ToolResult.Fail($"UserControl '{name}' sin UserControlScreenTemplatePart.");
                    tplPart.Source = template;
                    tplSet = true;
                }

                if (!string.IsNullOrWhiteSpace(propsXml))
                {
                    var propsPart = obj.Parts.Get<UserControlPropertiesPart>();
                    if (propsPart == null)
                        return ToolResult.Fail($"UserControl '{name}' sin UserControlPropertiesPart.");
                    propsPart.Source = propsXml;
                    propsSet = true;
                }

                obj.Save();

                Log.Info($"UserControl '{name}' actualizado. template={tplSet} props={propsSet}.");
                return ToolResult.Ok(new { objectName = name, screenTemplateSet = tplSet, propertiesXmlSet = propsSet });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en set_usercontrol_source '{name}'. screenTemplate intentado:\n{AttemptPreview(template)}\npropertiesXml intentado:\n{AttemptPreview(propsXml)}", ex);
                return ToolResult.Fail(BuildSaveError($"guardar UserControl '{name}'", ex));
            }
        }
    }
}
