using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Quita una variable del VariablesPart de un objeto. Es la operación INVERSA de add_variable /
    /// add_sdt_variable, por eso la usa el rollback de ExecutionEngine. Idempotente: si la variable no
    /// existe, no falla (devuelve removed=false).
    /// </summary>
    public class RemoveVariableTool : KbToolBase
    {
        public override string Name => "remove_variable";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Quita una variable del VariablesPart de un objeto (inversa de add_variable/add_sdt_variable). " +
            "Idempotente: si la variable no existe, no falla.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string", "Nombre del objeto"),
            Optional("objectType",   "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("variableName", "string", "Nombre de la variable a quitar (sin prefijo &)")
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string varName = GetString(parameters, "variableName");

            if (string.IsNullOrWhiteSpace(varName))
                return ToolResult.Fail("El parámetro 'variableName' no puede estar vacío.");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] remove_variable '&{varName}' en '{name}' tipo='{type}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");
                if (string.IsNullOrWhiteSpace(type))
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

                var vp = obj.Parts.Get<VariablesPart>();
                if (vp == null)
                    return ToolResult.Fail($"'{type}:{name}' no tiene VariablesPart.");

                var variable = vp.Variables.FirstOrDefault(v =>
                    string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                if (variable == null)
                {
                    Log.Info($"remove_variable: '&{varName}' no existe en '{type}:{name}' — nada que quitar.");
                    return ToolResult.Ok(new { removed = false, variableName = $"&{varName}", objectName = name, objectType = type });
                }

                vp.Variables.Remove(variable);
                obj.Save();
                Log.Info($"remove_variable '&{varName}' quitada de '{type}:{name}'.");
                return ToolResult.Ok(new { removed = true, variableName = $"&{varName}", objectName = name, objectType = type });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en remove_variable '&{varName}' en '{type}:{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"quitar variable '&{varName}' de '{type}:{name}'", ex));
            }
        }
    }
}
