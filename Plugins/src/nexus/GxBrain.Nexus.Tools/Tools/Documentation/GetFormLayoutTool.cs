using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Devuelve la estructura del WebForm de un objeto como árbol de layout compacto
    /// (contenedores, controles, captions), para dibujar wireframes/mockups de pantalla
    /// en la documentación funcional sin volcar el XML completo del form.
    /// </summary>
    public class GetFormLayoutTool : KbToolBase
    {
        public override string Name => "get_form_layout";

        public override string Description =>
            "Obtiene la estructura del WebForm de un WebPanel/WebComponent/Transaction/MasterPage " +
            "como árbol de layout compacto (tablas, grids, botones, campos, textblocks con sus " +
            "captions). Usar para dibujar wireframes o mockups de pantalla en la documentación " +
            "funcional, o cuando el usuario pregunte cómo está compuesta una pantalla. " +
            "NO devuelve estilos ni el XML crudo — solo la jerarquía visual.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre exacto del objeto con WebForm"),
            Optional("objectType", "string",
                "Tipo del objeto (WebPanel, WebComponent, Transaction, MasterPage). Auto-detecta si se omite.")
        );

        public override bool IsReadOnly => true;
        public override bool RequiresDiffApproval => false;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (string.IsNullOrWhiteSpace(name))
                return ToolResult.Fail("objectName es requerido.");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            try
            {
                var obj = FindObject(model, name, type);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                var wf = obj.Parts.Get<WebFormPart>();
                if (wf == null)
                    return ToolResult.Fail(
                        $"El objeto '{obj.Name}' ({obj.TypeDescriptor?.Name}) no tiene WebForm.");

                var xml = wf.Document?.OuterXml;
                var layout = FormLayoutParser.Parse(xml);
                if (layout == null && !string.IsNullOrEmpty(wf.EditableContent))
                    layout = FormLayoutParser.Parse(wf.EditableContent);

                if (layout == null)
                    return ToolResult.Fail($"No se pudo interpretar el WebForm de '{obj.Name}'.");

                return ToolResult.Ok(new
                {
                    objectName = obj.Name,
                    objectType = obj.TypeDescriptor?.Name ?? obj.Type.ToString(),
                    layout
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_form_layout para '{name}'.", ex);
                throw;
            }
        }
    }
}
