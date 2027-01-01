using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Nexus.Tools.Tools.Parts;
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
            Optional("length", "integer", "Longitud total. Para Numeric(12,2) usar length=12. Numeric sin length: 4", 0),
            Optional("decimals", "integer", "Decimales (solo para Numeric). Para Numeric(12,2) usar decimals=2", 0),
            Optional("parentLevelIndex", "integer", "Nivel padre (0=raíz)", 0),
            Required("description", "string", "Descripción del atributo clave al crearlo. Máximo 256 caracteres — se rechaza (sin truncar) si se supera."),
            Optional("checkOnly", "boolean", "Uso interno (rollback del plan), no lo uses.", false),
            Optional("rollback",  "boolean", "Uso interno (rollback del plan), no lo uses.", false)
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
            int    length    = GetInt(parameters,    "length", 0);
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
                if (GetBool(parameters, "rollback", false))
                    return RemoveLevel(trn, name, levelName);
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                bool present = FindParentOf(trn, levelName) != null;
                if (GetBool(parameters, "checkOnly", false))
                    return ToolResult.Ok(new { objectName = name, levelName, present });

                var change = Apply(model, trn, parameters);
                if (change.Error != null)
                    return ToolResult.Fail(change.Error);
                var parent = trn.Structure.GetLevels().ToList()[parentIdx];
                var child = parent.Levels.First(c => string.Equals(c.Name, levelName, StringComparison.OrdinalIgnoreCase));
                var attr = change.CreatedGlobal;
                bool created = attr != null;

                try { trn.Save(); }
                catch (Exception ex)
                {
                    Log.Error($"add_transaction_level: GeneXus rechazó el nivel '{levelName}' en '{name}'.", ex);
                    parent.Items.Remove(child); // el objeto queda en caché: no dejar el nivel rechazado en memoria
                    DeleteCreated(created ? attr : null);
                    return ToolResult.Fail(BuildSaveError($"agregar el nivel '{levelName}' a '{name}'", ex));
                }

                var savedLevel = SavedLevel(model, trn, levelName);
                var savedKey = savedLevel == null ? null : TransactionLevelAttributes.Find(savedLevel, attrName);
                var diff = new ReadBackDiff()
                    .Note(savedLevel == null ? "el nivel no quedó en la estructura" : null)
                    .Note(savedLevel != null && savedKey == null ? $"el nivel quedó sin el atributo '{attrName}'" : null)
                    .Note(savedKey != null && !savedKey.IsKey ? $"'{attrName}' no quedó como clave" : null)
                    .Result;
                if (diff != null)
                    return ReadBackFailed($"el nivel '{levelName}' de '{name}'", diff, () =>
                    {
                        parent.Items.Remove(child);
                        trn.Save();
                        if (created) attr.Delete();
                    });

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

        internal string CheckRequired(IReadOnlyDictionary<string, object> parameters)
            => ValidateRequiredParameters(parameters);

        // Arma el nivel en memoria sobre 'trn' SIN guardarla (lo hace el llamador). El atributo clave global
        // sí se graba aquí: el nivel lo referencia.
        internal AttributeChange Apply(Artech.Architecture.Common.Objects.KBModel model,
            Artech.Genexus.Common.Objects.Transaction trn, IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string objType   = GetString(parameters, "objectType");
            string levelName = GetString(parameters, "levelName");
            string attrName  = GetString(parameters, "keyAttributeName");
            string dataType  = GetString(parameters, "dataType", "Numeric");
            int    length    = GetInt(parameters,    "length", 0);
            int    decimals  = GetInt(parameters,    "decimals", 0);
            int    parentIdx = GetInt(parameters,    "parentLevelIndex", 0);
            string desc      = GetString(parameters, "description");
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Nivel {levelName} en {name}";

            if (FindParentOf(trn, levelName) != null)
                return AttributeChange.Failed($"La Transaction '{name}' ya tiene un nivel '{levelName}'.");

            var levels = trn.Structure.GetLevels().ToList();
            if (parentIdx >= levels.Count)
                return AttributeChange.Failed($"Nivel padre {parentIdx} no existe. La Transaction tiene {levels.Count} nivel(es).");
            var parent = levels[parentIdx];

            // Buscar o crear el atributo clave global (mismo patrón que add_transaction_attribute)
            var attr = FindAttribute(model, attrName);
            bool created = false;
            if (attr == null)
            {
                var edbType = MapDataType(dataType);
                if (edbType == null)
                    return AttributeChange.Failed(
                        $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

                var attrNameLenError = ValidateNameLength(attrName, "atributo", model, SignificantAttributeNameLengthProperty);
                if (attrNameLenError != null)
                    return AttributeChange.Failed(attrNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"atributo '{attrName}'");
                if (descLenError != null)
                    return AttributeChange.Failed(descLenError);

                attr = new Artech.Genexus.Common.Objects.Attribute(model);
                attr.Name = attrName;
                attr.Type = edbType.Value;
                // El largo por defecto es solo para Numeric: en otros tipos queda el del SDK.
                if (length <= 0 && edbType.Value == eDBType.NUMERIC) length = 4;
                if (length > 0)
                    attr.Length = length;
                if (decimals > 0)
                    attr.Decimals = decimals;
                if (!string.IsNullOrWhiteSpace(desc))
                    attr.Description = desc;
                attr.Save();
                var typeDiff = DataTypeWriter.Verify(Reread(model, attr), new DataTypeSpec
                {
                    Type = edbType,
                    Length = length > 0 ? length : (int?)null,
                    Decimals = decimals > 0 ? decimals : (int?)null
                }, null);
                if (typeDiff != null)
                    return AttributeChange.Failed(
                        ReadBackFailed($"el atributo '{attrName}'", typeDiff, () => attr.Delete()).Error);
                created = true;
                Log.Info($"Atributo global '{attrName}' creado. Tipo={edbType.Value}, Length={attr.Length}.");
            }

            // Crear el sub-nivel bajo el padre y agregarle el atributo clave
            var child = new TransactionLevel(parent);
            child.Name = levelName;
            parent.AddLevel(child);

            var trnAttr = child.AddAttribute(attr);
            trnAttr.IsKey = true;

            return new AttributeChange
            {
                CreatedGlobal   = created ? attr : null,
                RemoveFromLevel = () => parent.Items.Remove(child),
                LogMessage      = $"Sub-nivel '{levelName}' agregado a '{name}' con clave '{attrName}'.",
                // 'attributeName' además de 'keyAttribute': la validación del plan lee de ahí lo creado.
                Payload = new
                {
                    objectName       = name,
                    objectType       = objType,
                    levelName,
                    keyAttribute     = attrName,
                    attributeName    = attrName,
                    parentLevelIndex = parentIdx,
                    attributeCreated = created
                }
            };
        }

        // Nivel que contiene directamente al sub-nivel 'levelName', o null si no existe.
        private static TransactionLevel FindParentOf(Artech.Genexus.Common.Objects.Transaction trn, string levelName)
            => new[] { trn.Structure.Root }.Concat(trn.Structure.GetLevels())
                .FirstOrDefault(l => l.Levels.Any(c => string.Equals(c.Name, levelName, StringComparison.OrdinalIgnoreCase)));

        // Rollback del plan: quita el nivel que agregó la acción. Si ya no está, no hay nada que deshacer.
        private ToolResult RemoveLevel(Artech.Genexus.Common.Objects.Transaction trn, string name, string levelName)
        {
            var parent = trn == null ? null : FindParentOf(trn, levelName);
            if (parent == null) return ToolResult.Ok(new { objectName = name, levelName, removed = false });
            var child = parent.Levels.First(c => string.Equals(c.Name, levelName, StringComparison.OrdinalIgnoreCase));
            parent.Items.Remove(child);
            try { trn.Save(); }
            catch (Exception ex)
            {
                Log.Error($"add_transaction_level: no se pudo quitar el nivel '{levelName}' de '{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"quitar el nivel '{levelName}' de '{name}'", ex));
            }
            if (SavedLevel(GetCurrentModel(), trn, levelName) != null)
                return ReadBackFailed($"la eliminación del nivel '{levelName}' de '{name}'", "el nivel sigue en la estructura");
            return ToolResult.Ok(new { objectName = name, levelName, removed = true });
        }

        private static TransactionLevel SavedLevel(Artech.Architecture.Common.Objects.KBModel model,
            Artech.Genexus.Common.Objects.Transaction trn, string levelName)
        {
            var saved = (Artech.Genexus.Common.Objects.Transaction)Reread(model, trn);
            return FindParentOf(saved, levelName)?.Levels
                .First(c => string.Equals(c.Name, levelName, StringComparison.OrdinalIgnoreCase));
        }

        // El atributo que creó esta llamada no queda huérfano si el nivel no se pudo guardar.
        private void DeleteCreated(Artech.Genexus.Common.Objects.Attribute attr)
        {
            if (attr == null) return;
            try { attr.Delete(); }
            catch (Exception ex) { Log.Warn($"No se pudo borrar el atributo '{attr.Name}' creado por esta llamada: {ex.Message}"); }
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
