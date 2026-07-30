using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    public class AddTransactionAttributeTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC" };

        public override string Name => "add_transaction_attribute";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un atributo a una Transaction o BC. " +
            "Si el atributo global no existe en la KB y se provee 'dataType', lo crea primero. " +
            "Convención de nombre: prefijo con nombre de Transaction (ej: ClienteNombre).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",    "string",  "Nombre de la Transaction"),
            Required("objectType",    "string",  "Transaction o BC",
                new List<string> { "Transaction", "BC" }),
            Required("attributeName", "string",
                $"Nombre del atributo a agregar (se crea si no existe y se provee dataType). LIMITE ESTRICTO " +
                $"en ESTA KB: {GetMaxAttributeNameLength()} caracteres (SignificantAttributeNameLength, verificado " +
                $"contra el modelo activo ahora mismo — puede cambiar en cualquier momento, no lo asumas de una " +
                $"llamada anterior). Usa SIEMPRE el nombre MAS CORTO que describa el atributo, nunca te acerques " +
                $"a proposito al limite."),
            Optional("dataType",      "string",  "Tipo de dato al crear: VarChar, Numeric, Date, DateTime, Boolean, GUID"),
            Optional("length",        "integer", "Longitud total. Para Numeric(12,2) usar length=12", 0),
            Optional("decimals",      "integer", "Decimales (solo para Numeric). Para Numeric(12,2) usar decimals=2", 0),
            Optional("isPrimaryKey",  "boolean", "Si es parte de la clave primaria (*)", false),
            Optional("isNullable",    "boolean", "Si el atributo acepta nulos", false),
            Required("description",   "string",  "Descripción del atributo al crearlo. Máximo 256 caracteres — se rechaza (sin truncar) si se supera."),
            Required("columnTitle",   "string",
                "Título corto para grilla/tabla, derivado del concepto de 'description' pero LO MÁS CORTO POSIBLE " +
                "(una o pocas palabras, ej: 'Precio Final', 'Estado'). No es el nombre físico de la columna en la BD, es la etiqueta visual. " +
                "Solo aplica si el atributo se crea en este llamado (si ya existe en la KB, se ignora)."),
            Optional("levelIndex",    "integer", "Nivel de la Transaction (0=raíz)", 0)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Table;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string objType   = GetString(parameters, "objectType");
            string attrName  = GetString(parameters, "attributeName");
            string dataType  = GetString(parameters, "dataType");
            int    length    = GetInt(parameters,    "length");
            int    decimals  = GetInt(parameters,    "decimals", 0);
            bool   isPk      = GetBool(parameters,   "isPrimaryKey");
            bool   isNull    = GetBool(parameters,   "isNullable");
            string desc      = GetString(parameters, "description");
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Atributo {attrName} en {name}";
            string columnTitle = GetString(parameters, "columnTitle", string.Empty);
            if (string.IsNullOrWhiteSpace(columnTitle))
                columnTitle = attrName;
            int    levelIdx  = GetInt(parameters,    "levelIndex", 0);

            Log.Info($"[Sesión {session.SessionId}] Agregando '{attrName}' a '{objType}:{name}' nivel {levelIdx}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var trn = FindObject(model, name, objType) as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                var levels = trn.Structure.GetLevels().ToList();
                if (levelIdx >= levels.Count)
                    return ToolResult.Fail($"Nivel {levelIdx} no existe. La Transaction tiene {levels.Count} nivel(es).");

                var level = levels[levelIdx];

                // Si el atributo YA está en el nivel, lo más común es que sea el auto-generado por
                // create_object al crear la Transaction (mismo nombre por convención "{name}Id") — no un
                // duplicado real. Bug real, reproducido (Proveedor/ProveedorId): antes esto fallaba
                // siempre ("ya existe"), aunque el plan pedía exactamente ese mismo atributo como clave.
                // En vez de rechazar, actualiza sus propiedades (IsKey/IsNullable) para que coincida con
                // lo pedido — idempotente, no destructivo (no toca tipo/length si ya tenía datos reales).
                var existingAtLevel = level.GetAttribute(attrName);
                if (existingAtLevel != null)
                {
                    existingAtLevel.IsKey = isPk;
                    existingAtLevel.IsNullable = isNull
                        ? Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.True
                        : Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.False;
                    if (existingAtLevel.Attribute != null)
                        TrySetColumnTitle(existingAtLevel.Attribute, columnTitle);
                    trn.Save();
                    Log.Info($"Atributo '{attrName}' ya existía en nivel {levelIdx} de '{name}' (auto-generado) — propiedades actualizadas. IsKey={isPk}, IsNullable={isNull}.");
                    return ToolResult.Ok(new
                    {
                        attributeName    = attrName,
                        objectName       = name,
                        objectType       = objType,
                        levelIndex       = levelIdx,
                        isPrimaryKey     = isPk,
                        isNullable       = isNull,
                        attributeCreated = false
                    });
                }

                // Buscar o crear el atributo global
                var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                    .FirstOrDefault(a => string.Equals(a.Name, attrName, StringComparison.OrdinalIgnoreCase));

                bool created = false;
                if (attr == null)
                {
                    if (string.IsNullOrWhiteSpace(dataType))
                        return ToolResult.Fail(
                            $"Atributo global '{attrName}' no encontrado en la KB. " +
                            "Provea 'dataType' para crearlo automáticamente.");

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
                    TrySetColumnTitle(attr, columnTitle);
                    attr.Save();
                    created = true;
                    Log.Info($"Atributo global '{attrName}' creado. Tipo={edbType.Value}, Length={attr.Length}.");
                }

                // Agregar al nivel de la Transaction
                var trnAttr = level.AddAttribute(attr);
                trnAttr.IsKey = isPk;
                trnAttr.IsNullable = isNull
                    ? Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.True
                    : Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.False;

                trn.Save();

                Log.Info($"Atributo '{attrName}' agregado a nivel {levelIdx} de '{name}'. IsKey={isPk}, IsNullable={isNull}.");
                return ToolResult.Ok(new
                {
                    attributeName = attrName,
                    objectName    = name,
                    objectType    = objType,
                    levelIndex    = levelIdx,
                    isPrimaryKey  = isPk,
                    isNullable    = isNull,
                    attributeCreated = created
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_transaction_attribute '{attrName}' en '{name}'. Intentado: dataType='{dataType}' length={length} decimals={decimals} isPrimaryKey={isPk} isNullable={isNull} description='{desc}' columnTitle='{columnTitle}' levelIndex={levelIdx}.", ex);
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

        // Properties.ATT.ColumnTitle (verificado por reflection contra Artech.Genexus.Common.dll real,
        // build 18.14.5) — mapea al ID interno "VERTICAL_DESCRIPTION", el título de columna en grillas.
        // Best-effort: si falla, no debe tirar abajo la creación del atributo, solo se loguea.
        private void TrySetColumnTitle(Artech.Genexus.Common.Objects.Attribute attr, string columnTitle)
        {
            try { attr.SetPropertyValue(Artech.Genexus.Common.Properties.ATT.ColumnTitle, columnTitle); }
            catch (Exception ex) { Log.Warn($"No se pudo setear columnTitle ('{columnTitle}') en atributo '{attr?.Name}': {ex.Message}"); }
        }
    }
}
