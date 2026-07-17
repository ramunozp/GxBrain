using System;
using System.Collections.Generic;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class UpdateVariableTool : KbToolBase
    {
        public override string Name => "update_variable";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Modifica el tipo de dato, longitud y/o decimales de una variable existente en el VariablesPart de un objeto.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string",  "Nombre del objeto"),
            Optional("objectType",   "string",  "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("variableName", "string",  "Nombre de la variable (sin prefijo &)"),
            Required("dataType",     "string",  "Nuevo tipo de dato: VarChar, Numeric, Date, DateTime, Boolean, GUID"),
            Optional("length",       "integer", "Nueva longitud total. Para Numeric(12,2) usar length=12", 0),
            Optional("decimals",     "integer", "Decimales (solo para Numeric). Para Numeric(12,2) usar decimals=2", 0)
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name     = GetString(parameters, "objectName");
            string type     = GetString(parameters, "objectType");
            string varName  = GetString(parameters, "variableName");
            string dataType = GetString(parameters, "dataType");
            int    length   = GetInt(parameters,    "length");
            int    decimals = GetInt(parameters,    "decimals", 0);

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            var edbType = MapDataType(dataType);
            if (edbType == null)
                return ToolResult.Fail(
                    $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

            Log.Info($"[Sesión {session.SessionId}] Actualizando '&{varName}' en '{name}' tipo='{type}' → {dataType}.");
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
                    var lateValidation = ValidatePart(type, GxPart.Variables);
                    if (lateValidation != null) return lateValidation;
                }

                var vp = obj.Parts.Get<VariablesPart>();
                if (vp == null)
                    return ToolResult.Fail($"'{type}:{name}' no tiene VariablesPart.");

                var variable = vp.GetVariable(varName);
                if (variable == null)
                    return ToolResult.Fail($"Variable '&{varName}' no encontrada en '{type}:{name}'.");

                var prevType = variable.Type;
                variable.Type = edbType.Value;
                if (length > 0)
                    variable.Length = length;
                if (decimals > 0)
                    variable.Decimals = decimals;

                obj.Save();

                Log.Info($"update_variable '&{varName}' en '{type}:{name}': {prevType} → {edbType.Value}, Length={variable.Length}, Decimals={variable.Decimals}.");
                return ToolResult.Ok(new
                {
                    variableName = $"&{varName}",
                    previousType = prevType.ToString(),
                    newType      = edbType.Value.ToString(),
                    length       = variable.Length,
                    objectName   = name,
                    objectType   = type
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en update_variable '&{varName}' en '{type}:{name}'. Intentado: dataType='{dataType}' length={length} decimals={decimals}.", ex);
                return ToolResult.Fail(BuildSaveError($"actualizar variable '&{varName}' en '{type}:{name}'", ex));
            }
        }

        private static eDBType? MapDataType(string dataType)
        {
            switch (dataType?.ToLowerInvariant())
            {
                case "varchar":  return eDBType.VARCHAR;
                case "numeric":  return eDBType.NUMERIC;
                case "date":     return eDBType.DATE;
                case "datetime": return eDBType.DATETIME;
                case "boolean":  return eDBType.Boolean;
                case "guid":     return eDBType.GUID;
                default:         return null;
            }
        }
    }
}
