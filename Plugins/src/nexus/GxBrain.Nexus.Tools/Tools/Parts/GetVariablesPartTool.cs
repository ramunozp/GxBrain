using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class GetVariablesPartTool : KbToolBase
    {
        public override string Name => "get_variables_part";

        public override string Description =>
            "Obtiene las variables declaradas en un objeto GeneXus (VariablesPart). " +
            "Retorna nombre, descripción, tipo de dato, longitud y si está basada en un Domain o Atributo. " +
            "Aplica a: Procedure, DataProvider, Transaction, WebPanel, Panel, Report, MasterPage, BC, DataSelector.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener VariablesPart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithVariables as List<string>)
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Obteniendo VariablesPart de '{name}' tipo='{type}'.");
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
                    var lateValidation = ValidatePart(type, GxPart.Variables);
                    if (lateValidation != null) return lateValidation;
                }

                var vp = obj.Parts.Get<VariablesPart>();
                if (vp == null)
                    return ToolResult.Ok(new { objectName = name, objectType = type, variables = new object[0] });

                var variables = vp.Variables.Select(v =>
                {
                    ResolveCustomType(model, v, out var typeName, out var typeModule);
                    return new
                    {
                        name             = v.Name,
                        description      = v.Description,
                        dataType         = v.Type.ToString(),
                        length           = v.Length,
                        basedOnAttribute = v.AttributeBasedOn?.Name,
                        isCollection     = v.IsCollection,
                        // Solo SDT / External Object / tipos de usuario y similares (null si es primitivo).
                        typeName         = typeName,
                        sdtName          = v.Type == eDBType.GX_SDT ? typeName : null,
                        typeModule       = typeModule
                    };
                }).ToList();

                return ToolResult.Ok(new { objectName = name, objectType = type, variables });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_variables_part de '{type}:{name}'.", ex);
                throw;
            }
        }

        // Nombre y módulo del tipo personalizado (SDT, External Object, tipo de usuario...). API verificada por
        // reflexión: Variable.GetPropertyValue<AttCustomType>("ATTCUSTOMTYPE") (la propiedad CustomType es privada),
        // AttCustomType.Guid / GetDescription(KBModel) / GetEntityKey(KBModel, AttCustomType), KBObject.Get(KBModel, EntityKey).Module.
        private void ResolveCustomType(KBModel model, Variable v, out string typeName, out string typeModule)
        {
            typeName = null;
            typeModule = null;
            try
            {
                var ct = v.GetPropertyValue<AttCustomType>("ATTCUSTOMTYPE");
                if (ct == null || string.IsNullOrEmpty(ct.Guid)) return;
                var desc = ct.GetDescription(model);
                typeName = string.IsNullOrWhiteSpace(desc) ? null : desc;
                var key = AttCustomType.GetEntityKey(model, ct);
                if (key != null)
                    typeModule = KBObject.Get(model, key)?.Module?.Name;
            }
            catch (Exception ex)
            {
                Log.Warn($"get_variables_part: no se pudo resolver el tipo de '&{v?.Name}': {ex.Message}");
            }
        }
    }
}
