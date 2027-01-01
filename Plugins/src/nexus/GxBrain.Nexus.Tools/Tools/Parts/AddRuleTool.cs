using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class AddRuleTool : KbToolBase
    {
        public override string Name => "add_rule";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega una Rule al RulesPart de un objeto GeneXus sin modificar las reglas existentes. " +
            "Ejemplos: Parm(), Error(), Msg(), BeforeInsert, triggers, condiciones.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener RulesPart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithRules as List<string>),
            Required("rule", "string",
                "Texto de la rule a agregar. Ej: \"Error('Nombre requerido') if ClienteNombre.IsEmpty();\"")
        );

        public override string RequiredPart => GxPart.Rules;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithRules;

        internal string CheckRequired(IReadOnlyDictionary<string, object> parameters)
            => ValidateRequiredParameters(parameters);

        // Agrega la regla en memoria, SIN guardar el objeto (lo hace el llamador).
        internal PartChange Apply(Artech.Architecture.Common.Objects.KBObject obj, string type,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string rule = GetString(parameters, "rule");
            var rulesPart = obj.Parts.Get<RulesPart>();
            if (rulesPart == null)
                return PartChange.Failed($"'{type}:{name}' no tiene RulesPart.");

            string existing = rulesPart.Source ?? string.Empty;
            rulesPart.Source = existing.TrimEnd() + "\n" + rule;
            return new PartChange
            {
                Payload = new { rule, addedTo = $"{type}:{name}" },
                Undo = () => rulesPart.Source = existing
            };
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string rule = GetString(parameters, "rule");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Rules);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Agregando rule a '{name}' tipo='{type}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var perf = new PerfSteps(Log, Name, $"{type}:{name}");
                var obj = FindObject(model, name, type);
                perf.Lap("FindObject");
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

                var change = Apply(obj, type, parameters);
                perf.Lap("set-source");
                if (change.Error != null)
                    return ToolResult.Fail(change.Error);
                obj.Save();
                perf.Lap("obj.Save");

                var diff = ReadBackText.Missing("regla", rule, Reread(model, obj).Parts.Get<RulesPart>()?.Source);
                if (diff != null)
                    return ReadBackFailed($"las reglas de '{type}:{name}'", diff, () => { change.Undo(); obj.Save(); });

                return ToolResult.Ok(change.Payload);
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_rule en '{type}:{name}'. Rule intentada:\n{AttemptPreview(rule)}", ex);
                return ToolResult.Fail(BuildSaveError($"guardar rule en '{type}:{name}'", ex, rule));
            }
        }
    }
}
