using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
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
            Optional("autonumber",    "boolean",
                "Autonumeración de la clave. Solo para atributos clave Numeric sin decimales. " +
                "Ponlo al crear la clave, sin planificar después update_object_property AUTONUMBER.", false),
            Required("description",   "string",  "Descripción del atributo al crearlo. Máximo 256 caracteres — se rechaza (sin truncar) si se supera."),
            Required("columnTitle",   "string",
                "Título corto para grilla/tabla, derivado del concepto de 'description' pero LO MÁS CORTO POSIBLE " +
                "(una o pocas palabras, ej: 'Precio Final', 'Estado'). No es el nombre físico de la columna en la BD, es la etiqueta visual. " +
                "Solo aplica si el atributo se crea en este llamado (si ya existe en la KB, se ignora)."),
            Optional("levelIndex",    "integer", "Nivel de la Transaction (0=raíz)", 0),
            Optional("basedOnDomain", "string",
                "Domain del atributo nuevo (con o sin módulo). Requiere dataType; el tipo se hereda del dominio. " +
                "Para un atributo que ya existe usa update_object_property propertyName=Domain.", null)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Table;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string objType   = GetString(parameters, "objectType");
            string attrName  = GetString(parameters, "attributeName");
            int    levelIdx  = GetInt(parameters,    "levelIndex", 0);

            Log.Info($"[Sesión {session.SessionId}] Agregando '{attrName}' a '{objType}:{name}' nivel {levelIdx}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var perf = new PerfSteps(Log, Name, $"{name}.{attrName}");
                var trn = FindObject(model, name, objType) as Artech.Genexus.Common.Objects.Transaction;
                perf.Lap("FindObject");
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                var change = Apply(model, trn, parameters);
                if (change.Error != null)
                    return ToolResult.Fail(change.Error);

                perf = new PerfSteps(Log, Name, $"{name}.{attrName}");
                try
                {
                    trn.Save();
                }
                catch (Exception ex)
                {
                    Log.Error($"GeneXus rechazó guardar '{name}' al agregar '{attrName}'. Intentado: {DescribeAttempt(parameters)}.", ex);
                    Undo(change);
                    return ToolResult.Fail(BuildSaveError($"guardar Transaction '{name}'", ex));
                }
                perf.Lap("trn.Save");
                Log.Info(change.LogMessage);
                return ToolResult.Ok(change.Payload);
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_transaction_attribute '{attrName}' en '{name}'. Intentado: {DescribeAttempt(parameters)}.", ex);
                throw;
            }
        }

        private string DescribeAttempt(IReadOnlyDictionary<string, object> parameters)
            => string.Join(" ", parameters.Select(p => $"{p.Key}='{p.Value}'"));

        // Deshace un cambio aplicado cuyo guardado falló: primero la estructura, después el atributo global
        // (se restaura el que ya existía y se borra el que creó esta llamada, para no dejarlo huérfano).
        private void Undo(AttributeChange change)
        {
            try { change.RemoveFromLevel?.Invoke(); }
            catch (Exception ex) { Log.Warn($"No se pudo deshacer en memoria el cambio del nivel: {ex.Message}"); }
            try { change.RestoreGlobal?.Invoke(); }
            catch (Exception ex) { Log.Warn($"No se pudo restaurar el atributo global: {ex.Message}"); }
            try { change.CreatedGlobal?.Delete(); }
            catch (Exception ex) { Log.Warn($"No se pudo borrar el atributo '{change.CreatedGlobal.Name}' creado por esta llamada: {ex.Message}"); }
        }

        internal string CheckRequired(IReadOnlyDictionary<string, object> parameters)
            => ValidateRequiredParameters(parameters);

        // Aplica el cambio en memoria sobre la estructura de 'trn' SIN guardar la Transaction (lo hace el
        // llamador). El atributo global sí se graba aquí: el nivel lo referencia.
        internal AttributeChange Apply(Artech.Architecture.Common.Objects.KBModel model,
            Artech.Genexus.Common.Objects.Transaction trn, IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string objType   = GetString(parameters, "objectType");
            string attrName  = GetString(parameters, "attributeName");
            string dataType  = GetString(parameters, "dataType");
            int    length    = GetInt(parameters,    "length");
            int    decimals  = GetInt(parameters,    "decimals", 0);
            bool   isPk      = GetBool(parameters,   "isPrimaryKey");
            bool   isNull    = GetBool(parameters,   "isNullable");
            bool   autonumber    = GetBool(parameters, "autonumber");
            bool   hasAutonumber = parameters.ContainsKey("autonumber");
            string desc      = GetString(parameters, "description");
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Atributo {attrName} en {name}";
            var titles = TitleRules.Resolve(GetString(parameters, "columnTitle", string.Empty), attrName);
            string columnTitle = titles.columnTitle;
            int    levelIdx  = GetInt(parameters,    "levelIndex", 0);
            var    perf      = new PerfSteps(Log, Name, $"{name}.{attrName}");

            // Todo lo del dominio se comprueba antes de tocar nada: antes se ignoraba en silencio.
            string domainName = GetString(parameters, "basedOnDomain");
            Artech.Genexus.Common.Objects.Domain domain = null;
            if (!string.IsNullOrWhiteSpace(domainName))
            {
                domain = AttributeProperties.FindDomain(model, domainName);
                if (domain == null)
                    return AttributeChange.Failed($"El Domain '{domainName}' no existe en la KB.");
                if (string.IsNullOrWhiteSpace(dataType) || FindAttribute(model, attrName) != null)
                    return AttributeChange.Failed(
                        $"'basedOnDomain' solo aplica a un atributo nuevo con 'dataType'. Para '{attrName}' usa " +
                        "update_object_property propertyName=Domain.");
            }

            var levels = trn.Structure.GetLevels().ToList();
            perf.Lap("GetLevels");
            if (levelIdx >= levels.Count)
                return AttributeChange.Failed($"Nivel {levelIdx} no existe. La Transaction tiene {levels.Count} nivel(es).");

            var level = levels[levelIdx];

            // Si el atributo YA está en el nivel, lo más común es que sea el auto-generado por
            // create_object al crear la Transaction (mismo nombre por convención "{name}Id") — no un
            // duplicado real. Bug real, reproducido (Proveedor/ProveedorId): antes esto fallaba
            // siempre ("ya existe"), aunque el plan pedía exactamente ese mismo atributo como clave.
            // En vez de rechazar, actualiza sus propiedades (IsKey/IsNullable) para que coincida con
            // lo pedido — idempotente, no destructivo (no toca tipo/length si ya tenía datos reales).
            // Solo los atributos directos del nivel: GetAttribute del SDK también entra en los subniveles.
            var existingAtLevel = TransactionLevelAttributes.Find(level, attrName);
            if (existingAtLevel != null)
            {
                // Solo se cambia lo que la llamada pide: antes, sin isPrimaryKey, se quitaba la clave
                // (IsKey=false). Y el tipo/largo pedidos se ignoraban: la clave que GeneXus crea sola
                // quedaba con el tipo por omisión (Numeric(4)). El título de columna de un atributo que
                // ya existe no se toca.
                var existingAttr = existingAtLevel.Attribute;
                eDBType? requestedType = null;
                // Todo se valida antes de tocar nada.
                if (existingAttr != null)
                {
                    if (!string.IsNullOrWhiteSpace(dataType))
                    {
                        requestedType = MapDataType(dataType);
                        if (requestedType == null)
                            return AttributeChange.Failed($"Tipo de dato desconocido: {dataType}. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");
                    }
                    if (autonumber)
                    {
                        var autoError = AutonumberRule.Check(attrName,
                            parameters.ContainsKey("isPrimaryKey") ? isPk : existingAtLevel.IsKey,
                            (requestedType ?? existingAttr.Type) == eDBType.NUMERIC,
                            parameters.ContainsKey("decimals") ? decimals : existingAttr.Decimals);
                        if (autoError != null) return AttributeChange.Failed(autoError);
                    }
                }

                bool previousKey = existingAtLevel.IsKey;
                var previousNullable = existingAtLevel.IsNullable;
                Action restoreLevel = () =>
                {
                    existingAtLevel.IsKey = previousKey;
                    existingAtLevel.IsNullable = previousNullable;
                };
                if (parameters.ContainsKey("isPrimaryKey")) existingAtLevel.IsKey = isPk;
                if (parameters.ContainsKey("isNullable"))
                    existingAtLevel.IsNullable = isNull
                        ? Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.True
                        : Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.False;

                Action restoreGlobal = null;
                bool changesGlobal = existingAttr != null && (requestedType != null || length > 0
                    || parameters.ContainsKey("decimals") || hasAutonumber);
                if (changesGlobal)
                {
                    var snapshot = new AttributeSnapshot(existingAttr);
                    try
                    {
                        if (requestedType != null) existingAttr.Type = requestedType.Value;
                        if (length > 0) existingAttr.Length = length;
                        if (parameters.ContainsKey("decimals")) existingAttr.Decimals = decimals;
                        if (hasAutonumber) existingAttr.SetPropertyValue(AutonumberRule.PropertyName, autonumber);
                        // El setter de Type no marca el objeto como modificado y Save() no grabaría nada.
                        existingAttr.Dirty = true;
                        existingAttr.Save();
                        var diff = DataTypeWriter.Verify(model.Objects.Get(existingAttr.Key) ?? existingAttr, new DataTypeSpec
                        {
                            Type = requestedType,
                            Length = length > 0 ? length : (int?)null,
                            Decimals = parameters.ContainsKey("decimals") ? decimals : (int?)null
                        }, null);
                        if (diff != null)
                            throw new InvalidOperationException($"El atributo '{attrName}' no se guardó como se pidió: {diff}.");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"No se pudo guardar el atributo '{attrName}'; se restauran sus valores: {ex.Message}");
                        restoreLevel();
                        snapshot.Apply();
                        throw;
                    }
                    restoreGlobal = snapshot.Restore;
                    perf.Lap("attr.Save");
                }
                return new AttributeChange
                {
                    RemoveFromLevel = restoreLevel,
                    RestoreGlobal = restoreGlobal,
                    LogMessage = $"Atributo '{attrName}' ya existía en nivel {levelIdx} de '{name}' (auto-generado) — propiedades actualizadas. IsKey={isPk}, IsNullable={isNull}.",
                    Payload = new
                    {
                        attributeName    = attrName,
                        objectName       = name,
                        objectType       = objType,
                        levelIndex       = levelIdx,
                        isPrimaryKey     = isPk,
                        isNullable       = isNull,
                        attributeCreated = false
                    }
                };
            }

            // Buscar o crear el atributo global
            var attr = FindAttribute(model, attrName);
            perf.Lap("FindAttribute");

            bool created = false;
            if (attr == null)
            {
                if (string.IsNullOrWhiteSpace(dataType))
                    return AttributeChange.Failed(
                        $"Atributo global '{attrName}' no encontrado en la KB. " +
                        "Provea 'dataType' para crearlo automáticamente.");

                var edbType = MapDataType(dataType);
                if (edbType == null)
                    return AttributeChange.Failed(
                        $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

                if (autonumber)
                {
                    var autoError = AutonumberRule.Check(attrName, isPk, edbType.Value == eDBType.NUMERIC, decimals);
                    if (autoError != null)
                        return AttributeChange.Failed(autoError);
                }

                var attrNameLenError = ValidateNameLength(attrName, "atributo", model, SignificantAttributeNameLengthProperty);
                if (attrNameLenError != null)
                    return AttributeChange.Failed(attrNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"atributo '{attrName}'");
                if (descLenError != null)
                    return AttributeChange.Failed(descLenError);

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
                // Solo atributos nuevos y solo si el modelo pidió columnTitle: la etiqueta del formulario sale de ahí.
                if (titles.setContextualTitle) TrySetContextualTitle(attr, columnTitle);
                if (autonumber) attr.SetPropertyValue(AutonumberRule.PropertyName, true);
                attr.Save();
                perf.Lap("attr.Save");
                var diff = DataTypeWriter.Verify(model.Objects.Get(attr.Key) ?? attr, new DataTypeSpec
                {
                    Type = edbType,
                    Length = length > 0 ? length : (int?)null,
                    Decimals = decimals > 0 ? decimals : (int?)null
                }, null);
                if (diff != null)
                {
                    Log.Warn($"Atributo '{attrName}' no quedó como se pidió, se borra: {diff}");
                    attr.Delete();
                    return AttributeChange.Failed($"El atributo '{attrName}' no se guardó como se pidió: {diff}.");
                }
                if (domain != null)
                {
                    var assigned = AttributeProperties.Update(model, attr,
                        () => model.Objects.Get(attr.Key) ?? attr, "Domain", domainName, attrName, false);
                    if (!assigned.Success)
                    {
                        attr.Delete();
                        return AttributeChange.Failed(assigned.Error);
                    }
                }
                created = true;
                Log.Info($"Atributo global '{attrName}' creado. Tipo={edbType.Value}, Length={attr.Length}.");
            }

            // El atributo global ya existía: la autonumeración se pone sobre él.
            Action restoreExisting = null;
            if (hasAutonumber && !created)
            {
                if (autonumber)
                {
                    var autoError = AutonumberRule.Check(attrName, isPk, attr.Type == eDBType.NUMERIC, attr.Decimals);
                    if (autoError != null) return AttributeChange.Failed(autoError);
                }
                var snapshot = new AttributeSnapshot(attr);
                attr.SetPropertyValue(AutonumberRule.PropertyName, autonumber);
                attr.Save();
                restoreExisting = snapshot.Restore;
                perf.Lap("attr.Save");
            }

            // Agregar al nivel de la Transaction
            var trnAttr = level.AddAttribute(attr);
            trnAttr.IsKey = isPk;
            trnAttr.IsNullable = isNull
                ? Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.True
                : Artech.Genexus.Common.Parts.TableAttribute.IsNullableValue.False;

            return new AttributeChange
            {
                CreatedGlobal   = created ? attr : null,
                RestoreGlobal   = restoreExisting,
                RemoveFromLevel = () => level.Items.Remove(trnAttr), // Attributes es de solo lectura en el SDK
                LogMessage      = $"Atributo '{attrName}' agregado a nivel {levelIdx} de '{name}'. IsKey={isPk}, IsNullable={isNull}.",
                Payload = new
                {
                    attributeName = attrName,
                    objectName    = name,
                    objectType    = objType,
                    levelIndex    = levelIdx,
                    isPrimaryKey  = isPk,
                    isNullable    = isNull,
                    attributeCreated = created
                }
            };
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

        /// <summary>
        /// Reglas del título de un atributo nuevo, sin KB. columnTitle (lo que pidió el modelo) fija la
        /// etiqueta de columna y, si vino, también la etiqueta del formulario (ContextualTitle).
        /// Sin columnTitle la columna toma el nombre del atributo y el formulario queda como lo deriva GeneXus.
        /// </summary>
        public static class TitleRules
        {
            public static (string columnTitle, bool setContextualTitle) Resolve(string columnTitleParam, string attrName)
            {
                bool given = !string.IsNullOrWhiteSpace(columnTitleParam);
                return (given ? columnTitleParam : attrName, given);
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

        // Properties.ATT.ContextualTitle: etiqueta del formulario (verificada por ilspycmd en Artech.Genexus.Common.dll
        // de GX16 y GX18; distinta de ColumnTitle). Best-effort como TrySetColumnTitle: un fallo se loguea.
        private void TrySetContextualTitle(Artech.Genexus.Common.Objects.Attribute attr, string title)
        {
            try { attr.SetPropertyValue(Artech.Genexus.Common.Properties.ATT.ContextualTitle, title); }
            catch (Exception ex) { Log.Warn($"No se pudo setear ContextualTitle ('{title}') en atributo '{attr?.Name}': {ex.Message}"); }
        }
    }
}
