using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Parts.ExternalObject;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxExternalObject = Artech.Genexus.Common.Objects.ExternalObject;

namespace GxBrain.Nexus.Tools.Tools.Exo
{
    public class AddExternalMethodTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "ExternalObject" };

        public override string Name => "add_external_method";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un método a un ExternalObject (EXOStructure.ExternalMethods) sin tocar los " +
            "métodos existentes. Define nombre, tipo de retorno y opciones (longitud, colección).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",  "string",  "Nombre del ExternalObject"),
            Required("methodName",  "string",
                $"Nombre del método externo a agregar. LIMITE ESTRICTO en ESTA KB: " +
                $"{GetMaxAttributeNameLength()} caracteres (verificado contra el modelo activo ahora mismo, " +
                $"puede cambiar). Usa SIEMPRE el nombre MAS CORTO que describa el método, nunca te acerques " +
                $"a proposito al limite."),
            Optional("returnType",  "string",  "Tipo de retorno: VarChar, Numeric, Date, DateTime, Boolean, GUID", "VarChar"),
            Optional("length",      "integer", "Longitud del tipo de retorno", 0),
            Optional("isCollection","boolean", "Si el retorno es colección", false),
            Optional("description", "string",  "Descripción del método. Máximo 256 caracteres — se rechaza (sin truncar) si se supera."),
            Optional("externalType","string",  "ExternalType (nombre del tipo externo nativo, opcional)")
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.EXOStructure;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name         = GetString(parameters, "objectName");
            string methodName   = GetString(parameters, "methodName");
            string returnType   = GetString(parameters, "returnType", "VarChar");
            int    length       = GetInt(parameters,    "length");
            bool   isCollection = GetBool(parameters,   "isCollection");
            string desc         = GetString(parameters, "description");
            string externalType = GetString(parameters, "externalType");

            Log.Info($"[Sesión {session.SessionId}] Agregando método externo '{methodName}' a ExternalObject '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var methodNameLenError = ValidateNameLength(methodName, "método externo", model, SignificantAttributeNameLengthProperty);
                if (methodNameLenError != null)
                    return ToolResult.Fail(methodNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"método '{methodName}'");
                if (descLenError != null)
                    return ToolResult.Fail(descLenError);

                var exo = FindObject(model, name, "ExternalObject") as GxExternalObject;
                if (exo == null)
                    return ToolResult.Fail($"ExternalObject '{name}' no encontrado en la KB.");

                var edbType = MapDataType(returnType);
                if (edbType == null)
                    return ToolResult.Fail(
                        $"Tipo de retorno desconocido: '{returnType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

                var structPart = exo.EXOStructure;
                if (structPart == null)
                    return ToolResult.Fail($"ExternalObject '{name}' no tiene EXOStructure.");

                // Evitar duplicados por nombre
                bool exists = structPart.ExternalMethods
                    .Cast<ExternalObjectMethod>()
                    .Any(m => string.Equals(m.Name, methodName, StringComparison.OrdinalIgnoreCase));
                if (exists)
                    return ToolResult.Fail($"El método '{methodName}' ya existe en ExternalObject '{name}'.");

                var method = new ExternalObjectMethod(structPart)
                {
                    Name = methodName,
                    Type = edbType.Value,
                    IsCollection = isCollection
                };
                if (length > 0)
                    method.Length = length;
                if (!string.IsNullOrWhiteSpace(desc))
                    method.Description = desc;
                if (!string.IsNullOrWhiteSpace(externalType))
                    method.ExternalType = externalType;

                structPart.ExternalMethods.Add(method);
                exo.Save();

                Log.Info($"Método externo '{methodName}' agregado a '{name}'. Tipo={edbType.Value}, Length={length}, Collection={isCollection}.");
                return ToolResult.Ok(new
                {
                    methodName,
                    objectName   = name,
                    objectType   = "ExternalObject",
                    returnType,
                    isCollection
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_external_method '{methodName}' en '{name}'. Intentado: returnType='{returnType}' length={length} isCollection={isCollection} description='{desc}' externalType='{externalType}'.", ex);
                throw;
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
