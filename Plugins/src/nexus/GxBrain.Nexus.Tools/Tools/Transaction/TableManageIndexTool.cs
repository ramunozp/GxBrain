using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    public class TableManageIndexTool : KbToolBase
    {
        // Comprueba contra la KB que la acción se puede hacer, sin escribir (DryRun y rollback del plan).
        private const string ValidateOnlyParam = "validateOnly";
        // Con validateOnly: el mismo plan borra antes un índice con ese nombre.
        private const string ReplacesDroppedParam = "replacesDropped";

        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC", "Table" };

        public override string Name => "table_manage_index";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Gestiona índices de tabla en una Transaction o Table. " +
            "action='list': lista índices existentes. " +
            "action='create': crea un índice con los atributos especificados. " +
            "action='drop': elimina un índice por nombre. " +
            "Si la Transaction tiene más de un nivel (subnivel), pasa 'levelIndex' con el nivel que " +
            "te interesa (0=raíz) — sin especificarlo se asume el nivel 0, NUNCA el nivel de un " +
            "subnivel. Alternativa: pasar objectType='Table' con el nombre físico de la tabla del " +
            "nivel (el campo 'levelTable' que devuelve get_transaction_attributes).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction o Table"),
            Required("objectType", "string", "Transaction, BC o Table",
                new List<string> { "Transaction", "BC", "Table" }),
            Required("action", "string", "Acción a realizar",
                new List<string> { "create", "drop", "list" }),
            Optional("indexName",  "string",  "Nombre del índice (requerido para create y drop)", null),
            Optional("columns",    "string",  "Atributos separados por coma (requerido para create)", null),
            Optional("isUnique",   "boolean", "Si el índice es único. Default: false", false),
            // Con objectType='Transaction'/'BC', una Transaction con más de un nivel tiene una tabla
            // física DISTINTA por nivel (ej. Factura=nivel 0, FacturaLineas=nivel 1) — sin este
            // parámetro, siempre se resolvía el nivel 0 en silencio, devolviendo índices de la tabla
            // equivocada para cualquier nivel > 0 sin ningún error ni aviso (bug real, reproducido
            // 2026-07-21: se preguntó por índices de 'Factura' esperando los de 'FacturaLineas' y la
            // tool devolvió 'tableName:Factura' sin que nada indicara el desvío). Mismo nombre y
            // convención que ya usan get_transaction_attributes/add_transaction_attribute.
            Optional("levelIndex", "integer", "Índice de nivel de la Transaction (0 = nivel raíz). Ignorado si objectType='Table'. Por defecto: 0.", 0),
            Optional(ValidateOnlyParam,    "boolean", "Uso interno (validación del plan), no lo uses.", false),
            Optional(ReplacesDroppedParam, "boolean", "Uso interno (validación del plan), no lo uses.", false)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Index;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string type      = GetString(parameters, "objectType");
            string action    = GetString(parameters, "action")?.Trim().ToLowerInvariant();
            string indexName = GetString(parameters, "indexName", null)?.Trim();
            string columns   = GetString(parameters, "columns", null);
            bool   isUnique  = GetBool(parameters, "isUnique");
            int    levelIdx  = GetInt(parameters, "levelIndex", 0);
            bool   validateOnly    = GetBool(parameters, ValidateOnlyParam);
            bool   replacesDropped = validateOnly && GetBool(parameters, ReplacesDroppedParam);

            Log.Info($"[Sesión {session.SessionId}] table_manage_index action='{action}' en '{type}:{name}' nivel {levelIdx}.");

            var partCheck = ValidatePart(type, GxPart.Index);
            if (partCheck != null) return partCheck;

            var formatError = IndexRequestValidator.Validate(action, indexName, columns);
            if (formatError != null) return ToolResult.Fail(formatError);

            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var table = ResolveTable(model, name, type, levelIdx, out var resolveError);
                if (resolveError != null)
                    return ToolResult.Fail(resolveError);

                if (table == null)
                    return ToolResult.Fail($"No se encontró la tabla física para '{name}'.");

                switch (action)
                {
                    case "list":   return List(table);
                    case "create": return Create(model, table, indexName, columns, isUnique, validateOnly, replacesDropped);
                    default:       return Drop(model, table, indexName, validateOnly);
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error en table_manage_index '{action}' en '{name}'. Intentado: indexName='{indexName}' columns='{columns}' isUnique={isUnique}.", ex);
                return ToolResult.Fail(BuildSaveError($"table_manage_index '{action}' en '{name}'", ex));
            }
        }

        // Tabla física del objeto (nivel de la Transaction, o la Table). error != null si la Transaction o el nivel no existen.
        private static Table ResolveTable(KBModel model, string name, string type, int levelIdx, out string error)
        {
            error = null;
            if (type == "Transaction" || type == "BC")
            {
                var trn = FindObject(model, name, type) as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null)
                {
                    error = $"Transaction '{name}' no encontrada en la KB.";
                    return null;
                }
                var levels = trn.Structure.GetLevels().ToList();
                if (levelIdx < 0 || levelIdx >= levels.Count)
                {
                    error = $"Nivel {levelIdx} no existe. Total niveles: {levels.Count}.";
                    return null;
                }
                return levels[levelIdx].AssociatedTable;
            }
            return Table.GetAll(model)
                .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        // Estado previo: create → al deshacer se borra el índice; drop → al deshacer se recrea con su definición.
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string type      = GetString(parameters, "objectType");
            string action    = GetString(parameters, "action")?.Trim().ToLowerInvariant();
            string indexName = GetString(parameters, "indexName", null)?.Trim();
            int    levelIdx  = GetInt(parameters, "levelIndex", 0);

            var model = GetCurrentModel();
            if (model == null || string.IsNullOrWhiteSpace(indexName)) return null;
            var table = ResolveTable(model, name, type, levelIdx, out _);
            if (table == null) return null;
            var existing = TableIndexStore.Find(table, indexName);

            switch (action)
            {
                case "create":
                    if (existing != null) return null; // la acción falla sin escribir
                    return new UndoState(() =>
                    {
                        var t = ResolveTable(GetCurrentModel(), name, type, levelIdx, out var err);
                        if (err != null) return ToolResult.Fail(err);
                        var idx = t == null ? null : TableIndexStore.Find(t, indexName);
                        if (idx == null)
                            return ToolResult.Ok(new { dropped = false, indexName, objectName = name });
                        TableIndexStore.Drop(GetCurrentModel(), t, idx);
                        return ToolResult.Ok(new { dropped = true, indexName, objectName = name });
                    });

                case "drop":
                    if (existing == null || existing.Source == IndexSource.Automatic) return null;
                    if (!IndexSnapshot.TryFrom(existing.Name, existing.IndexType == IndexType.Unique,
                            existing.IndexStructure.Members.Select(m =>
                                (m.Attribute?.Name, m.Order == IndexOrder.Descending)), out var snapshot))
                        return null; // miembros descendentes o sin atributo: no se pueden recrear tal cual
                    return new UndoState(() =>
                    {
                        var t = ResolveTable(GetCurrentModel(), name, type, levelIdx, out var err);
                        if (err != null) return ToolResult.Fail(err);
                        if (t == null) return ToolResult.Fail($"No se encontró la tabla física para '{name}': no se recreó '{snapshot.Name}'.");
                        if (TableIndexStore.Find(t, snapshot.Name) != null)
                            return ToolResult.Ok(new { created = false, indexName = snapshot.Name, tableName = t.Name });
                        var attrs = snapshot.Columns
                            .Select(c => Artech.Genexus.Common.Objects.Attribute.Get(GetCurrentModel(), c)).ToList();
                        var missing = snapshot.Columns.Where((c, i) => attrs[i] == null).ToList();
                        if (missing.Count > 0)
                            return ToolResult.Fail($"No se recreó '{snapshot.Name}': atributos ya no existen en la KB: {string.Join(", ", missing)}.");
                        TableIndexStore.Create(GetCurrentModel(), t, snapshot.Name, snapshot.IsUnique, attrs);
                        return ToolResult.Ok(new { created = true, indexName = snapshot.Name, tableName = t.Name });
                    });

                default:
                    return null;
            }
        }

        private static ToolResult List(Table table)
        {
            var indexes = TableIndexStore.IndexesOf(table)
                .Select(i => new
                {
                    name       = i.Name,
                    indexType  = i.IndexType.ToString(),
                    source     = i.Source.ToString(),
                    members    = i.IndexStructure.Members.Select(m => m.Attribute?.Name ?? "?").ToList(),
                    descending = i.IndexStructure.Members.Where(m => m.Order == IndexOrder.Descending)
                                  .Select(m => m.Attribute?.Name ?? "?").ToList()
                })
                .ToList();
            return ToolResult.Ok(new { tableName = table.Name, count = indexes.Count, indexes });
        }

        private static ToolResult Create(KBModel model, Table table, string indexName, string columns,
            bool isUnique, bool validateOnly, bool replacesDropped)
        {
            indexName = indexName.ToUpperInvariant();
            var colNames = IndexRequestValidator.ParseColumns(columns);
            var attributes = colNames.Select(c => Artech.Genexus.Common.Objects.Attribute.Get(model, c)).ToList();
            var missing = colNames.Where((c, i) => attributes[i] == null).ToList();
            if (missing.Count > 0)
                return ToolResult.Fail($"Atributos no encontrados en la KB: {string.Join(", ", missing)}.");

            var owner = replacesDropped ? null : TableIndexStore.OwnerOf(model, indexName);
            if (owner != null)
                return ToolResult.Fail($"Ya existe un índice '{indexName}' en la tabla '{owner.Name}'. Usa otro nombre.");

            if (validateOnly)
                return ToolResult.Ok(new { validated = true, indexName, tableName = table.Name });

            var idx = TableIndexStore.Create(model, table, indexName, isUnique, attributes);
            return ToolResult.Ok(new
            {
                created   = idx.Name,
                tableName = table.Name,
                indexType = idx.IndexType.ToString(),
                columns   = colNames
            });
        }

        private static ToolResult Drop(KBModel model, Table table, string indexName, bool validateOnly)
        {
            var idx = TableIndexStore.Find(table, indexName);
            if (idx == null)
            {
                var names = TableIndexStore.IndexesOf(table).Select(i => i.Name).ToList();
                return ToolResult.Fail($"La tabla '{table.Name}' no tiene un índice '{indexName}'. " +
                    $"Índices de la tabla: {(names.Count == 0 ? "ninguno" : string.Join(", ", names))}.");
            }
            if (idx.Source == IndexSource.Automatic)
                return ToolResult.Fail($"'{idx.Name}' es un índice automático de GeneXus (clave primaria o foránea) y no se borra a mano.");

            var realName = idx.Name;
            if (validateOnly)
                return ToolResult.Ok(new { validated = true, indexName = realName, tableName = table.Name });

            TableIndexStore.Drop(model, table, idx);
            return ToolResult.Ok(new { dropped = realName, tableName = table.Name });
        }
    }
}
