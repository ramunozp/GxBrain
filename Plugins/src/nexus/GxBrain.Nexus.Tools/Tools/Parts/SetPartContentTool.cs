using System;
using System.Collections.Generic;
using Artech.Common.Diagnostics;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using ApiObj = Artech.Genexus.Common.Objects.API;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class SetPartContentTool : KbToolBase
    {
        public override string Name => "set_part_content";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Reemplaza el contenido completo de un Part de un objeto GeneXus. " +
            "ATENCIÓN: sobreescribe todo el contenido existente del Part. " +
            "Para agregar eventos/reglas/variables sin borrar los existentes, " +
            "usar add_event, add_rule o add_variable.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a modificar"),
            Optional("objectType", "string", "Tipo del objeto GeneXus. Si se omite, se auto-detecta.", null),
            Required("partName",   "string",
                "Part a modificar: SourcePart, RulesPart, EventsPart, ServiceGroupSourcePart, DocumentationPart"),
            Required("content",    "string",
                "Nuevo contenido completo del Part (texto GeneXus)")
        );

        private static string BuildSaveError(string name, string type, string part, Exception ex, string attemptedContent = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"GeneXus rechazó guardar '{type}:{name}' ({part}): {ex.Message}");
            // ValidationException trae el detalle REAL (línea/regla que falló) en Output.ErrorText —
            // sin esto, el LLM solo ve "Validation ... failed." y corrige a ciegas, sin converger nunca.
            if (ex is ValidationException vex && vex.Output != null && vex.Output.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("DETALLE DE GENEXUS:");
                sb.AppendLine(vex.Output.ErrorText);
            }
            // Bug real, reproducido (Factura, src0056 "Missed ';'"): el detalle cita "Line: N" pero sin
            // el código real a la vista, el corrector no sabe qué había en esa línea.
            if (!string.IsNullOrWhiteSpace(attemptedContent))
            {
                sb.AppendLine();
                sb.AppendLine("CONTENIDO INTENTADO (rechazado por GeneXus):");
                sb.AppendLine(AttemptPreview(attemptedContent));
            }
            sb.AppendLine();
            sb.AppendLine("GUÍA DE CORRECCIÓN:");
            sb.AppendLine("- El error de validación puede estar en CUALQUIER Part del objeto, no solo en la que editas.");
            sb.AppendLine("  REGLAS OBLIGATORIAS:");
            sb.AppendLine("  1. Re-leer VariablesPart con get_variables_part — variables mal definidas son causa común.");
            sb.AppendLine("  2. Si el código usa SDT colección: NUNCA usar ':='. Patrón:&Item = new() → &Item.Prop = valor → &Coleccion.Add(&Item).");
            sb.AppendLine("  3. Verificar que todas las variables referenciadas estén declaradas en el objeto.");
            sb.AppendLine("  4. Si el error dice 'Invalid attribute' (u otro nombre de atributo/campo desconocido): ese atributo NO EXISTE en esa tabla, punto. NO lo reescribas igual ni con un nombre parecido por memoria o suposición — vuelve a llamar a get_transaction_attributes/get_variables_part de esa tabla ANTES de reintentar y usa EXCLUSIVAMENTE los nombres que aparecen tal cual en esa respuesta.");
            sb.AppendLine("  5. Tras corregir, SIEMPRE re-leer las Parts involucradas antes de re-intentar set_part_content.");
            return sb.ToString().TrimEnd();
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string part    = GetString(parameters, "partName");
            string content = GetString(parameters, "content", string.Empty);

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, part);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Actualizando '{part}' de '{name}' tipo='{type}' ({content?.Length ?? 0} chars).");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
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

                switch (part)
                {
                    case GxPart.Source:
                        if (obj is DataProvider dp)
                            dp.DataProviderSource.Source = content;
                        else
                        {
                            var procPart = obj.Parts.Get<ProcedurePart>();
                            if (procPart == null)
                                return ToolResult.Fail($"'{type}:{name}' no expone SourcePart accesible en este SDK.");
                            procPart.Source = content;
                        }
                        break;
                    case GxPart.Rules:
                        var rulesPart = obj.Parts.Get<RulesPart>();
                        if (rulesPart == null)
                            return ToolResult.Fail($"'{type}:{name}' no expone RulesPart en este SDK.");
                        rulesPart.Source = content;
                        break;
                    case GxPart.Events:
                        var eventsPart = obj.Parts.Get<EventsPart>();
                        if (eventsPart == null)
                            return ToolResult.Fail($"'{type}:{name}' no expone EventsPart en este SDK.");
                        eventsPart.Source = content;
                        break;
                    case GxPart.ServiceSource:
                        var apiObj = obj as ApiObj;
                        if (apiObj == null)
                            return ToolResult.Fail($"'{type}:{name}' no es un objeto API.");
                        apiObj.ServiceGroupSource.Source = content;
                        break;
                    case GxPart.Documentation:
                    {
                        // DocumentationPart.Content es de solo lectura en el SDK; el texto se
                        // escribe en su WikiPage (Page.Content tiene setter; EditableContent está obsoleto).
                        var docPart = obj.Parts.Get<DocumentationPart>();
                        if (docPart == null)
                            return ToolResult.Fail($"'{type}:{name}' no expone DocumentationPart en este SDK.");
                        if (docPart.Page == null)
                            return ToolResult.Fail($"'{type}:{name}': DocumentationPart sin página wiki asociada, no se puede escribir.");
                        docPart.Page.Content = content;
                        break;
                    }
                    default:
                        return ToolResult.Fail($"set_part_content para '{part}' no está soportado. Solo: SourcePart, RulesPart, EventsPart, ServiceGroupSourcePart, DocumentationPart.");
                }

                obj.Save();
                return ToolResult.Ok(new { objectName = name, partName = part, bytesWritten = content.Length });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en set_part_content '{part}' de '{type}:{name}'. Contenido intentado:\n{AttemptPreview(content)}", ex);
                return ToolResult.Fail(BuildSaveError(name, type, part, ex, content));
            }
        }
    }
}
