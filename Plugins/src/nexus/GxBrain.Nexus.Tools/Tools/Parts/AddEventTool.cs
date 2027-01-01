using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class AddEventTool : KbToolBase
    {
        private static readonly HashSet<string> _predefinedEvents =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Start", "Refresh", "Load", "After Trn", "Exit" };

        public override string Name => "add_event";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un Event handler al EventsPart de un objeto GeneXus. " +
            "Aplica solo a Transaction, WebPanel y Panel. " +
            "Eventos predefinidos: Start, Refresh, Load, After Trn, Exit. " +
            "Eventos de usuario: cualquier nombre entre comillas simples.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener EventsPart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithEvents as List<string>),
            Required("eventName",  "string",
                "Nombre del evento: Start | Refresh | Load | After Trn | Exit | 'NombrePersonalizado'"),
            Required("eventCode",  "string",
                "Código GeneXus del event handler")
        );

        public override string RequiredPart => GxPart.Events;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithEvents;

        private static string BuildSaveError(string name, string type, string eventName, Exception ex, string attemptedCode = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"GeneXus rechazó guardar evento '{eventName}' en '{type}:{name}': {ex.Message}");
            // ValidationException trae el detalle REAL (línea/regla que falló) en Output.ErrorText —
            // sin esto, el LLM solo ve "Validation ... failed." y corrige a ciegas, sin converger nunca.
            if (ex is Artech.Common.Diagnostics.ValidationException vex && vex.Output != null && vex.Output.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("DETALLE DE GENEXUS:");
                sb.AppendLine(vex.Output.ErrorText);
            }
            // Bug real, reproducido (Factura, src0056 "Missed ';'"): el detalle cita "Line: N" pero sin
            // el código real a la vista, el corrector no sabe qué había en esa línea — lo escribió
            // varios turnos atrás. Mostrarlo siempre junto al error.
            if (!string.IsNullOrWhiteSpace(attemptedCode))
            {
                sb.AppendLine();
                sb.AppendLine("CÓDIGO INTENTADO (rechazado por GeneXus):");
                sb.AppendLine(AttemptPreview(attemptedCode));
            }
            sb.AppendLine();
            sb.AppendLine("GUÍA DE CORRECCIÓN:");
            sb.AppendLine("- Si el código usa variables SDT colección (ej: Messages, cualquier tipo con isCollection=true): NUNCA usar ':=' ni asignación directa.");
            sb.AppendLine("  Patrón obligatorio: &Item = new() → &Item.Propiedad = valor → &Coleccion.Add(&Item)");
            sb.AppendLine("  Ejemplo: &Message = new()  /  &Message.Description = &HolaMundo  /  &Messages.Add(&Message)");
            sb.AppendLine("- Usar get_variables_part para verificar el tipo exacto de cada variable antes de escribir código.");
            sb.AppendLine("- Verificar que todas las variables referenciadas estén declaradas en el objeto.");
            sb.AppendLine("- Si el error dice 'Invalid attribute' (u otro nombre de atributo/campo desconocido): ese atributo NO EXISTE en esa tabla, punto. NO lo reescribas igual ni con un nombre parecido por memoria o suposición — vuelve a llamar a get_transaction_attributes/get_variables_part de esa tabla ANTES de reintentar y usa EXCLUSIVAMENTE los nombres que aparecen tal cual en esa respuesta.");
            return sb.ToString().TrimEnd();
        }

        internal string CheckRequired(IReadOnlyDictionary<string, object> parameters)
            => ValidateRequiredParameters(parameters);

        // Agrega el evento en memoria, SIN guardar el objeto (lo hace el llamador).
        internal PartChange Apply(Artech.Architecture.Common.Objects.KBObject obj, string type,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string eventName = GetString(parameters, "eventName");
            string code      = GetString(parameters, "eventCode");
            var evtPart = obj.Parts.Get<EventsPart>();
            if (evtPart == null)
                return PartChange.Failed($"'{type}:{name}' no tiene EventsPart.");

            // Normalizar nombre: quitar comillas si el caller ya las incluyó
            string normalizedName = eventName.Trim('\'');

            // Eventos predefinidos van sin comillas; los de usuario con comillas simples
            string evtLabel = _predefinedEvents.Contains(normalizedName)
                ? normalizedName
                : $"'{normalizedName}'";

            string existing = evtPart.Source ?? string.Empty;
            string newBlock = $"\nEvent {evtLabel}\n{code}\nEndEvent\n";
            evtPart.Source = existing.TrimEnd() + newBlock;
            return new PartChange
            {
                Payload = new { eventName, addedTo = $"{type}:{name}" },
                Undo = () => evtPart.Source = existing
            };
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string type      = GetString(parameters, "objectType");
            string eventName = GetString(parameters, "eventName");
            string code      = GetString(parameters, "eventCode");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Events);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Agregando evento '{eventName}' a '{name}' tipo='{type}'.");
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
                    var lateValidation = ValidatePart(type, GxPart.Events);
                    if (lateValidation != null) return lateValidation;
                }

                var change = Apply(obj, type, parameters);
                if (change.Error != null)
                    return ToolResult.Fail(change.Error);
                obj.Save();

                var diff = ReadBackText.Missing("evento", code, Reread(model, obj).Parts.Get<EventsPart>()?.Source);
                if (diff != null)
                    return ReadBackFailed($"los eventos de '{type}:{name}'", diff, () => { change.Undo(); obj.Save(); });

                return ToolResult.Ok(change.Payload);
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_event '{eventName}' en '{type}:{name}'. Código intentado:\n{AttemptPreview(code)}", ex);
                return ToolResult.Fail(BuildSaveError(name, type, eventName, ex, code));
            }
        }
    }
}
