using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class AddVariableTool : KbToolBase
    {
        public override string Name => "add_variable";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega una variable primitiva al VariablesPart de un objeto. " +
            "Soporta: tipo primitivo (VarChar, Numeric, Date, DateTime, Boolean, GUID), Domain o Attribute. " +
            "Para Numeric puede especificar 'decimals' para precisión decimal. " +
            "Para variables basadas en SDT (Messages, SDT custom, etc.) usar add_sdt_variable. " +
            "Aplica a objetos con VariablesPart: Procedure, WebPanel, Transaction, etc.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",       "string",  "Nombre del objeto"),
            Optional("objectType",       "string",  "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("variableName",     "string",
                $"Nombre de la variable (sin prefijo &). LIMITE ESTRICTO en ESTA KB: " +
                $"{GetMaxAttributeNameLength()} caracteres (verificado contra el modelo activo ahora mismo, " +
                $"puede cambiar). Usa SIEMPRE el nombre MAS CORTO que describa la variable, nunca te acerques " +
                $"a proposito al limite."),
            Optional("dataType",         "string",  "Tipo de dato: VarChar, Numeric, Date, DateTime, Boolean, GUID"),
            Optional("length",           "integer", "Longitud total. Para Numeric(12,2) usar length=12", 0),
            Optional("decimals",         "integer", "Decimales (solo para Numeric). Para Numeric(12,2) usar decimals=2", 0),
            Optional("basedOnDomain",    "string",  "Nombre de Domain en que se basa"),
            Optional("basedOnAttribute", "string",  "Nombre de Atributo en que se basa"),
            Required("description", "string", "Descripción de la variable, detallando qué almacena y su propósito. Máximo 256 caracteres — se rechaza (sin truncar) si se supera."),
            Required("columnTitle", "string",
                "Título corto para grilla/tabla, derivado del concepto de 'description' pero LO MÁS CORTO POSIBLE " +
                "(una o pocas palabras, ej: 'Precio Final', 'Estado'). No es el nombre interno de la variable, es la etiqueta visual.")
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name       = GetString(parameters, "objectName");
            string type       = GetString(parameters, "objectType");
            string varName    = GetString(parameters, "variableName");
            string dataType   = GetString(parameters, "dataType");
            int    length     = GetInt(parameters,    "length");
            int    decimals   = GetInt(parameters,    "decimals", 0);
            string domainName = GetString(parameters, "basedOnDomain");
            string attribName = GetString(parameters, "basedOnAttribute");
            string desc = GetString(parameters, "description", string.Empty);
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Variable &{varName} para {name}";
            string columnTitle = GetString(parameters, "columnTitle", string.Empty);
            if (string.IsNullOrWhiteSpace(columnTitle))
                columnTitle = varName;

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            if (string.IsNullOrWhiteSpace(dataType)
                && string.IsNullOrWhiteSpace(domainName)
                && string.IsNullOrWhiteSpace(attribName))
                return ToolResult.Fail("Debe especificar 'dataType', 'basedOnDomain' o 'basedOnAttribute'. Para SDT usar add_sdt_variable.");

            Log.Info($"[Sesión {session.SessionId}] add_variable '&{varName}' en '{name}' tipo='{type}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var varNameLenError = ValidateNameLength(varName, "variable", model, SignificantAttributeNameLengthProperty);
                if (varNameLenError != null)
                    return ToolResult.Fail(varNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"variable '&{varName}'");
                if (descLenError != null)
                    return ToolResult.Fail(descLenError);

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

                // ToList() antes de iterar: vp.Variables es la colección viva del SDK y puede mutar
                // durante la enumeración (efecto colateral interno de GeneXus tras un Save() previo),
                // lo que tira "Collection was modified; enumeration operation may not execute".
                bool exists = vp.Variables.Cast<Variable>().ToList().Any(v =>
                    string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                if (exists)
                    return ToolResult.Fail($"La variable '&{varName}' ya existe en '{type}:{name}'.");

                if (!string.IsNullOrWhiteSpace(attribName))
                {
                    var variable = new Variable(vp);
                    variable.Name = varName;
                    variable.Description = desc;
                    TrySetColumnTitle(variable, columnTitle);
                    var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                        .FirstOrDefault(a => string.Equals(a.Name, attribName, StringComparison.OrdinalIgnoreCase));
                    if (attr == null)
                        return ToolResult.Fail($"Atributo '{attribName}' no encontrado en la KB.");
                    variable.AttributeBasedOn = attr;
                    if (decimals > 0) variable.Decimals = decimals;
                    vp.Variables.Add(variable);
                    obj.Save();
                    Log.Info($"add_variable '&{varName}' creada en '{type}:{name}'. Basada en atributo '{attribName}'.");
                    return ToolResult.Ok(new { variableName = $"&{varName}", basedOn = attribName, objectName = name, objectType = type });
                }
                else if (!string.IsNullOrWhiteSpace(domainName))
                {
                    var variable = new Variable(vp);
                    variable.Name = varName;
                    variable.Description = desc;
                    TrySetColumnTitle(variable, columnTitle);
                    var domain = Domain.GetAll(model)
                        .FirstOrDefault(d => string.Equals(d.Name, domainName, StringComparison.OrdinalIgnoreCase));
                    if (domain == null)
                        return ToolResult.Fail($"Domain '{domainName}' no encontrado en la KB.");
                    variable.DomainBasedOn = domain;
                    if (decimals > 0) variable.Decimals = decimals;
                    vp.Variables.Add(variable);
                    obj.Save();
                    Log.Info($"add_variable '&{varName}' creada en '{type}:{name}'. Basada en domain '{domainName}'.");
                    return ToolResult.Ok(new { variableName = $"&{varName}", basedOn = domainName, objectName = name, objectType = type });
                }
                else
                {
                    var edbType = MapDataType(dataType);
                    if (edbType == null)
                        return ToolResult.Fail($"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID. Para SDT usar add_sdt_variable.");

                    var variable = new Variable(vp);
                    variable.Name = varName;
                    variable.Description = desc;
                    TrySetColumnTitle(variable, columnTitle);
                    variable.Type = edbType.Value;
                    if (length > 0)
                        variable.Length = length;
                    if (decimals > 0)
                        variable.Decimals = decimals;
                    vp.Variables.Add(variable);
                    obj.Save();
                    Log.Info($"add_variable '&{varName}' creada en '{type}:{name}'. Tipo={edbType}, Length={length}.");
                    return ToolResult.Ok(new { variableName = $"&{varName}", dataType = edbType.ToString(), length = length, objectName = name, objectType = type });
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_variable '&{varName}' en '{type}:{name}'. Intentado: dataType='{dataType}' length={length} decimals={decimals} basedOnDomain='{domainName}' basedOnAttribute='{attribName}' description='{desc}' columnTitle='{columnTitle}'.", ex);
                return ToolResult.Fail(BuildSaveError($"guardar variable '&{varName}' en '{type}:{name}'", ex));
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

        // "VERTICAL_DESCRIPTION" es el mismo ID interno que Properties.ATT.ColumnTitle (verificado por
        // reflection contra Artech.Genexus.Common.dll real). Variable no tiene una clase Properties.VAR
        // tipada con esta constante, pero hereda el mismo sistema genérico de propiedades (PropertiesObject)
        // que Attribute, así que el ID se reusa. Best-effort: si esta build/tipo de objeto no lo soporta,
        // no debe tirar abajo la creación de la variable — solo se loguea y sigue.
        private const string ColumnTitlePropertyId = "VERTICAL_DESCRIPTION";

        private void TrySetColumnTitle(Variable variable, string columnTitle)
        {
            try { variable.SetPropertyValue(ColumnTitlePropertyId, columnTitle); }
            catch (Exception ex) { Log.Warn($"No se pudo setear columnTitle ('{columnTitle}') en variable '{variable?.Name}': {ex.Message}"); }
        }
    }
}
