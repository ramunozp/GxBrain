using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class GetEventsPartTool : KbToolBase
    {
        public override string Name => "get_events_part";

        public override string Description =>
            "Obtiene los Events de un objeto GeneXus (EventsPart). " +
            "Contiene eventos como Start, Refresh, Load, After Trn, Exit, " +
            "eventos de usuario ('NombreEvento') y botones. " +
            "Aplica solo a Transaction, WebPanel y Panel.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener EventsPart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithEvents as List<string>)
        );

        public override string RequiredPart => GxPart.Events;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithEvents;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Events);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Obteniendo EventsPart de '{name}' tipo='{type}'.");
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
                    var lateValidation = ValidatePart(type, GxPart.Events);
                    if (lateValidation != null) return lateValidation;
                }

                var eventsPart = obj.Parts.Get<EventsPart>();
                return ToolResult.Ok(new
                {
                    objectName = name,
                    objectType = type,
                    events     = eventsPart?.Source ?? string.Empty
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_events_part de '{type}:{name}'.", ex);
                throw;
            }
        }
    }
}
