using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// Crea un sub-nivel (relación 1:N) en una Transaction/BC con su atributo clave.
    /// API real 18.15.13 (reflexión): new TransactionLevel(parent) → parent.AddLevel(child) →
    /// child.AddAttribute(attr) con IsKey=true. add_transaction_attribute NO crea niveles.
    /// </summary>
    public class AddTransactionLevelTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC" };

        public override string Name => "add_transaction_level";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Crea un sub-nivel (relación 1:N) en una Transaction/BC junto con su atributo clave. " +
            "Ej: cabecera Factura con sub-nivel Líneas. El atributo clave se crea si no existe y se provee 'dataType'.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction"),
            Required("objectType", "string", "Transaction o BC",
                new List<string> { "Transaction", "BC" }),
            Required("levelName", "string", "Nombre del sub-nivel a crear"),
            Required("keyAttributeName", "string",
                $"Atributo clave del sub-nivel (se crea si no existe y se provee dataType). LIMITE ESTRICTO " +
                $"en ESTA KB: {GetMaxAttributeNameLength()} caracteres (SignificantAttributeNameLength, verificado " +
                $"contra el modelo activo ahora mismo). Usa SIEMPRE el nombre MAS CORTO que describa el atributo, " +
                $"nunca te acerques a proposito al limite."),
            Optional("dataType", "string",
                "Tipo del atributo clave al crearlo: VarChar, Numeric, Date, DateTime, Boolean, GUID", "Numeric"),
            Optional("length", "integer", "Longitud total. Para Numeric(12,2) usar length=12", 4),
            Optional("decimals", "integer", "Decimales (solo para Numeric). Para Numeric(12,2) usar decimals=2", 0),
            Optional("parentLevelIndex", "integer", "Nivel padre (0=raíz)", 0),
            Required("description", "string", "Descripción del atributo clave al crearlo. Máximo 256 caracteres — se rechaza (sin truncar) si se supera.")
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Table;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string objType   = GetString(parameters, "objectType");
            string levelName = GetString(parameters, "levelName");
            string attrName  = GetString(parameters, "keyAttributeName");
            string dataType  = GetString(parameters, "dataType", "Numeric");
            int    length    = GetInt(parameters,    "length", 4);
            int    decimals  = GetInt(parameters,    "decimals", 0);
            int    parentIdx = GetInt(parameters,    "parentLevelIndex", 0);
            string desc      = GetString(parameters, "description");
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Nivel {levelName} en {name}";

            Log.Info($"[Sesión {session.SessionId}] Agregando sub-nivel '{levelName}' a '{objType}:{name}' bajo nivel {parentIdx}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var trn = FindObject(model, name, objType) as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                var levels = trn.Structure.GetLevels().ToList();
                if (parentIdx >= levels.Count)
                    return ToolResult.Fail($"Nivel padre {parentIdx} no existe. La Transaction tiene {levels.Count} nivel(es).");
                var parent = levels[parentIdx];

                // Buscar o crear el atributo clave global (mismo patrón que add_transaction_attribute)
                var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                    .FirstOrDefault(a => string.Equals(a.Name, attrName, StringComparison.OrdinalIgnoreCase));
                bool created = false;
                if (attr == null)
                {
                    var edbType = MapDataType(dataType);
                    if (edbType == null)
                        return ToolResult.Fail(
                            $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

                    var attrNameLenError = ValidateNameLength(attrName, "atributo", model, SignificantAttributeNameLengthProperty);
                    if (attrNameLenError != null)
                        return ToolResult.Fail(attrNameLenError);
                    var descLenError = ValidateDescriptionLength(desc, $"atributo '{attrName}'");
                    if (descLenError != null)
                        return ToolResult.Fail(descLenError);

                    attr = new Artech.Genexus.Common.Objects.Attribute(model);
                    attr.Name = attrName;
                    attr.Type = edbType.Value;
                    if (length > 0)
                        attr.Length = length;
                    if (decimals > 0)
                        attr.Decimals = decimals;
                    if (!string.IsNullOrWhiteSpace(desc))
                        attr.Description = desc;
                    attr.Save();
                    created = true;
                    Log.Info($"Atributo global '{attrName}' creado. Tipo={edbType.Value}, Length={attr.Length}.");
                }

                // Crear el sub-nivel bajo el padre y agregarle el atributo clave
                var child = new TransactionLevel(parent);
                child.Name = levelName;
                parent.AddLevel(child);

                var trnAttr = child.AddAttribute(attr);
                trnAttr.IsKey = true;

                trn.Save();

                Log.Info($"Sub-nivel '{levelName}' agregado a '{name}' con clave '{attrName}'.");
                return ToolResult.Ok(new
                {
                    objectName       = name,
                    objectType       = objType,
                    levelName,
                    keyAttribute     = attrName,
                    parentLevelIndex = parentIdx,
                    attributeCreated = created
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_transaction_level '{levelName}' en '{name}'. Intentado: keyAttributeName='{attrName}' dataType='{dataType}' length={length} decimals={decimals} parentLevelIndex={parentIdx} description='{desc}'.", ex);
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
