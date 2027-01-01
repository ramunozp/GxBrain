using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// Setea el contenido del WebForm (WebFormPart.EditableContent) de un WebPanel/WorkWith.
    /// El formato es un GxMultiForm XML; los controles/celdas usan class="..." que referencia
    /// clases del DSO/Theme aplicado al objeto. Permite ejercitar el uso del diseño (DSO) en el form.
    /// </summary>
    public class SetWebFormContentTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "WebPanel", "WorkWith", "Panel", "MasterPage" };

        public override string Name => "set_webform_content";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => _applicable;

        public override string Description =>
            "Setea el WebForm (WebFormPart.EditableContent) de un WebPanel/WorkWith con un GxMultiForm XML. " +
            "Los controles usan class=... para referenciar clases del DSO/Theme aplicado.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto web"),
            Optional("objectType", "string", "Tipo (WebPanel, WorkWith, Panel, MasterPage). Si se omite, se auto-detecta.", null),
            Required("content",    "string", "Contenido del WebForm (GxMultiForm XML)")
        );

        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            var model = GetCurrentModel();
            var old = (model == null ? null : FindObject(model, name, type))?.Parts.Get<WebFormPart>()?.EditableContent;
            if (old == null) return null;

            return new UndoState(() =>
            {
                var obj = FindObject(GetCurrentModel(), name, type);
                var part = obj?.Parts.Get<WebFormPart>();
                if (part == null) return ToolResult.Fail($"Objeto '{name}' no encontrado: no se repuso su WebForm.");
                if (part.EditableContent != old)
                {
                    part.EditableContent = old;
                    obj.Save();
                }
                return ToolResult.Ok(new { objectName = name, restored = true });
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string content = GetString(parameters, "content");

            Log.Info($"[Sesión {session.SessionId}] set_webform_content '{type}:{name}' ({content?.Length ?? 0} chars).");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                var wf = obj.Parts.Get<WebFormPart>();
                if (wf == null)
                    return ToolResult.Fail($"'{name}' no tiene WebFormPart.");

                var previous = wf.EditableContent;
                wf.EditableContent = content;
                obj.Save();
                var diff = ReadBackText.MissingControls(content, Reread(model, obj).Parts.Get<WebFormPart>()?.EditableContent);
                if (diff != null)
                    return ReadBackFailed($"el WebForm de '{name}'", diff,
                        () => { wf.EditableContent = previous; obj.Save(); });

                Log.Info($"WebForm de '{name}' actualizado.");
                return ToolResult.Ok(new { objectName = name, length = content?.Length ?? 0 });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en set_webform_content '{name}'. Contenido intentado:\n{AttemptPreview(content)}", ex);
                return ToolResult.Fail(BuildSaveError($"guardar WebForm de '{type}:{name}'", ex));
            }
        }
    }
}
