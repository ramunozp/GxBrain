using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class GetPartContentTool : KbToolBase
    {
        public override string Name => "get_part_content";

        public override string Description =>
            "Obtiene el contenido de un Part específico de un objeto GeneXus. " +
            "Valida que el Part exista para ese tipo antes de acceder al SDK. " +
            "Usar get_available_parts primero para saber qué Parts están disponibles.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto GeneXus"),
            Optional("objectType", "string", "Tipo del objeto (Transaction, Procedure, WebPanel, etc.). Si se omite, se auto-detecta.", null),
            Required("partName",   "string",
                "Part a obtener: SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart, DocumentationPart. " +
                "Para la estructura de un SDT usar get_sdt_structure; para índices de una tabla, table_manage_index con action='list'.")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string part = GetString(parameters, "partName");

            Log.Info($"[Sesión {session.SessionId}] Obteniendo '{part}' de '{type}:{name}'.");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, part);
                if (earlyValidation != null) return earlyValidation;
            }

            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = GetLiveKbObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                {
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                    var lateValidation = ValidatePart(type, part);
                    if (lateValidation != null) return lateValidation;
                }

                object content = null;
                switch (part)
                {
                    case GxPart.Source:
                        content = GetSourcePartTool.GetSourceCode(obj);
                        break;
                    case GxPart.Rules:
                        content = obj.Parts.Get<RulesPart>()?.Source ?? string.Empty;
                        break;
                    case GxPart.Events:
                        content = obj.Parts.Get<EventsPart>()?.Source ?? string.Empty;
                        break;
                    case GxPart.Variables:
                        return new GetVariablesPartTool()
                            .Execute(session, parameters);
                    case GxPart.WebForm:
                    {
                        var wf = obj.Parts.Get<WebFormPart>();
                        content = !string.IsNullOrEmpty(wf?.EditableContent)
                            ? wf.EditableContent
                            : (wf?.Document?.OuterXml ?? string.Empty);
                        // Dump diagnóstico al log (el reporte puede fallar al guardar)
                        Log.Info($"[WebForm dump] {name}:\r\n===WEBFORM-BEGIN===\r\n{content}\r\n===WEBFORM-END===");
                        break;
                    }
#if GX16
                    case GxPart.DesignTokens:
                    case GxPart.DesignStyles:
                    case GxPart.DesignElements:
                        return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
                    case GxPart.DesignTokens:
                        content = obj.Parts.Get<DesignTokensPart>()?.Source ?? string.Empty;
                        Log.Info($"[DSO Tokens dump] {name}:\r\n===DSOTOKENS-BEGIN===\r\n{content}\r\n===DSOTOKENS-END===");
                        break;
                    case GxPart.DesignStyles:
                        content = obj.Parts.Get<DesignStylesPart>()?.Source ?? string.Empty;
                        Log.Info($"[DSO Styles dump] {name}:\r\n===DSOSTYLES-BEGIN===\r\n{content}\r\n===DSOSTYLES-END===");
                        break;
                    case GxPart.DesignElements:
                        content = obj.Parts.Get<DesignElementsPart>()?.Source ?? string.Empty;
                        break;
#endif
                    case GxPart.Documentation:
                    {
                        // Pestaña Documentation (DocumentationPart, SDK verificado). Si el objeto no la
                        // expone es un error, NO contenido vacío — el llamador debe poder distinguirlos.
                        var docPart = obj.Parts.Get<DocumentationPart>();
                        if (docPart == null)
                            return ToolResult.Fail($"'{type}:{name}' no expone DocumentationPart en este SDK.");
#if GX16
                        content = docPart.Page?.EditableContent ?? string.Empty;
#else
                        content = docPart.Content ?? string.Empty;
#endif
                        break;
                    }
                    default:
                        return ToolResult.Fail($"get_part_content para '{part}' aún no soportado. Usar la tool específica.");
                }

                return ToolResult.Ok(new { objectName = name, objectType = type, partName = part, content });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_part_content '{part}' de '{type}:{name}'.", ex);
                throw;
            }
        }
    }
}
