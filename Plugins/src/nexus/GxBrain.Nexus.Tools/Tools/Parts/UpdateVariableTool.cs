using System;
using System.Collections.Generic;
using System.Linq;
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
            "Modifica una variable existente en el VariablesPart de un objeto: su descripción y/o su tipo de dato, " +
            "longitud y decimales. Todos los cambios son opcionales pero debe venir al menos uno " +
            "(solo descripción, solo tipo, o ambos).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string",  "Nombre del objeto"),
            Optional("objectType",   "string",  "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("variableName", "string",  "Nombre de la variable (sin prefijo &)"),
            Optional("dataType",     "string",  "Nuevo tipo de dato: VarChar, Numeric, Date, DateTime, Boolean, GUID. Omitir si solo cambia la descripción."),
            Optional("description",  "string",  "Nueva descripción de la variable (qué almacena y su propósito). Máximo 256 caracteres — se rechaza sin truncar si se supera. Omitir si solo cambia el tipo."),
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
            string desc     = GetString(parameters, "description", string.Empty);

            var changes = UpdateVariableChangeSet.From(dataType, length, decimals, desc);
            if (!changes.HasAnyChange)
                return ToolResult.Fail(UpdateVariableChangeSet.NoChangesError);

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            eDBType? edbType = null;
            if (changes.ChangesType)
            {
                edbType = MapDataType(dataType);
                if (edbType == null)
                    return ToolResult.Fail(
                        $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");
            }
            if (changes.ChangesDescription)
            {
                var descLenError = ValidateDescriptionLength(desc, $"variable '&{varName}'");
                if (descLenError != null) return ToolResult.Fail(descLenError);
            }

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

                // GetVariable devuelve una estándar suelta aunque no esté en la parte: guardarla no cambia nada.
                var plainName = varName.TrimStart('&');
                var variable = vp.Variables.Cast<Variable>().ToList()
                    .FirstOrDefault(v => string.Equals(v.Name, plainName, StringComparison.OrdinalIgnoreCase));
                if (variable == null)
                    return ToolResult.Fail(vp.GetVariable(plainName) != null
                        ? $"'&{plainName}' es una variable estándar que '{type}:{name}' no tiene agregada: no hay nada que actualizar."
                        : $"Variable '&{plainName}' no encontrada en '{type}:{name}'.");

                var prevType = variable.Type;
                var prevDesc = variable.Description;
                var prevLength = variable.Length;
                var prevDecimals = variable.Decimals;
                var prevAttribute = variable.AttributeBasedOn;
                var prevDomain = variable.DomainBasedOn;
                if (edbType != null)
                    variable.Type = edbType.Value;
                if (length > 0)
                    variable.Length = length;
                if (decimals > 0)
                    variable.Decimals = decimals;
                if (changes.ChangesDescription)
                    variable.Description = desc;

                vp.Dirty = true; // Variable.Type usa un set silencioso que no marca la parte
                obj.Save();

                var saved = Reread(model, obj).Parts.Get<VariablesPart>()?.Variables.Cast<Variable>().ToList()
                    .FirstOrDefault(v => string.Equals(v.Name, plainName, StringComparison.OrdinalIgnoreCase));
                var diff = new VariableReadBack
                {
                    Type = edbType,
                    Length = length > 0 ? length : (int?)null,
                    Decimals = decimals > 0 ? decimals : (int?)null,
                    Description = changes.ChangesDescription ? desc : null
                }.Mismatch(saved == null ? null : VariableReadBack.From(saved));
                if (diff != null)
                    return ReadBackFailed($"la variable '&{plainName}' de '{type}:{name}'", diff, () =>
                    {
                        // La base (atributo o dominio) define tipo y largo.
                        if (prevAttribute != null) variable.AttributeBasedOn = prevAttribute;
                        else if (prevDomain != null) variable.DomainBasedOn = prevDomain;
                        else
                        {
                            variable.Type = prevType;
                            variable.Length = prevLength;
                            variable.Decimals = prevDecimals;
                        }
                        variable.Description = prevDesc;
                        vp.Dirty = true;
                        obj.Save();
                    });

                Log.Info($"update_variable '&{varName}' en '{type}:{name}': {prevType} → {variable.Type}, descripción '{prevDesc}' → '{variable.Description}', Length={variable.Length}, Decimals={variable.Decimals}.");
                return ToolResult.Ok(new
                {
                    variableName = $"&{varName}",
                    previousType = prevType.ToString(),
                    newType      = variable.Type.ToString(),
                    length       = variable.Length,
                    previousDescription = prevDesc,
                    description  = variable.Description,
                    objectName   = name,
                    objectType   = type
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en update_variable '&{varName}' en '{type}:{name}'. Intentado: dataType='{dataType}' description='{desc}' length={length} decimals={decimals}.", ex);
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
