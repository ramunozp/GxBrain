using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class GetRulesPartTool : KbToolBase
    {
        public override string Name => "get_rules_part";

        public override string Description =>
            "Obtiene las Rules de un objeto GeneXus (RulesPart). " +
            "Incluye: Parm(), Error(), Msg(), triggers (BeforeInsert, etc.), " +
            "condiciones y reglas de negocio. " +
            "NO aplica a SDT, Domain, Dashboard, Image, ni objetos sin código.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener RulesPart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithRules as List<string>)
        );

        public override string RequiredPart => GxPart.Rules;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithRules;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Rules);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Obteniendo RulesPart de '{name}' tipo='{type}'.");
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
                    var lateValidation = ValidatePart(type, GxPart.Rules);
                    if (lateValidation != null) return lateValidation;
                }

                var rulesPart = obj.Parts.Get<RulesPart>();
                return ToolResult.Ok(new
                {
                    objectName = name,
                    objectType = type,
                    rules      = rulesPart?.Source ?? string.Empty
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_rules_part de '{type}:{name}'.", ex);
                throw;
            }
        }
    }
}
