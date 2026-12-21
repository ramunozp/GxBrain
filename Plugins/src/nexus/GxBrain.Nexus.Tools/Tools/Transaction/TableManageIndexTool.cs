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
    public class TableManageIndexTool : KbToolBase
    {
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
            Optional("levelIndex", "integer", "Índice de nivel de la Transaction (0 = nivel raíz). Ignorado si objectType='Table'. Por defecto: 0.", 0)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Index;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string type      = GetString(parameters, "objectType");
            string action    = GetString(parameters, "action");
            string indexName = GetString(parameters, "indexName", null);
            string columns   = GetString(parameters, "columns", null);
            bool   isUnique  = GetBool(parameters, "isUnique");
            int    levelIdx  = GetInt(parameters, "levelIndex", 0);

            Log.Info($"[Sesión {session.SessionId}] table_manage_index action='{action}' en '{type}:{name}' nivel {levelIdx}.");

            var partCheck = ValidatePart(type, GxPart.Index);
            if (partCheck != null) return partCheck;

            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                Table table = null;
                string tableName = name;

                if (type == "Transaction" || type == "BC")
                {
                    var trn = FindObject(model, name, type) as Artech.Genexus.Common.Objects.Transaction;
                    if (trn == null)
                        return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");
                    var levels = trn.Structure.GetLevels().ToList();
                    if (levelIdx >= levels.Count)
                        return ToolResult.Fail($"Nivel {levelIdx} no existe. Total niveles: {levels.Count}.");
                    table = levels[levelIdx].AssociatedTable;
                    tableName = table?.Name ?? name;
                }
                else
                {
                    table = Table.GetAll(model)
                        .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                }

                switch (action)
                {
                    case "list":
                    {
                        var tableNameUpper = tableName.ToUpperInvariant();
                        var indexes = Index.GetAll(model)
                            .Where(i => i.Name.StartsWith(tableNameUpper, StringComparison.OrdinalIgnoreCase))
                            .Select(i => new
                            {
                                name      = i.Name,
                                indexType = i.IndexType.ToString(),
                                members   = i.IndexStructure?.Members
                                    .Select(m => m.Attribute?.Name ?? "?")
                                    .ToList()
                            })
                            .ToList();
                        return ToolResult.Ok(new { tableName, count = indexes.Count, indexes });
                    }

                    case "create":
                    {
                        if (string.IsNullOrWhiteSpace(indexName))
                            return ToolResult.Fail("'indexName' es requerido para action='create'.");
                        if (string.IsNullOrWhiteSpace(columns))
                            return ToolResult.Fail("'columns' es requerido para action='create'. Separar atributos por coma.");
                        if (table == null)
                            return ToolResult.Fail($"No se encontró la tabla física para '{name}'.");

                        var idx = Index.Create(model);
                        idx.Name      = indexName.ToUpperInvariant();
                        idx.IndexType = isUnique
                            ? Artech.Genexus.Common.IndexType.Unique
                            : Artech.Genexus.Common.IndexType.NoDuplicate;

                        var colNames = columns.Split(',')
                            .Select(c => c.Trim())
                            .Where(c => !string.IsNullOrEmpty(c))
                            .ToList();

                        var missing = new List<string>();
                        foreach (var colName in colNames)
                        {
                            var attr = Artech.Genexus.Common.Objects.Attribute.Get(model, colName);
                            if (attr == null) { missing.Add(colName); continue; }
                            var member = new IndexMember(idx.IndexStructure)
                            {
                                Attribute = attr,
                                Order     = Artech.Genexus.Common.IndexOrder.Ascending
                            };
                            idx.IndexStructure.Members.Add(member);
                        }

                        if (missing.Count > 0)
                            return ToolResult.Fail($"Atributos no encontrados en la KB: {string.Join(", ", missing)}.");

                        // El Index se asocia a la tabla por su colección (no por Parent — no pertenece a módulos).
                        table.TableIndexes.AddIndex(idx);
                        idx.Save();
                        return ToolResult.Ok(new
                        {
                            created   = idx.Name,
                            tableName,
                            indexType = idx.IndexType.ToString(),
                            columns   = colNames
                        });
                    }

                    case "drop":
                    {
                        if (string.IsNullOrWhiteSpace(indexName))
                            return ToolResult.Fail("'indexName' es requerido para action='drop'.");

                        var idx = Index.Get(model, indexName.ToUpperInvariant())
                               ?? Index.Get(model, indexName);
                        if (idx == null)
                            return ToolResult.Fail($"Índice '{indexName}' no encontrado en la KB.");

                        idx.Delete();
                        return ToolResult.Ok(new { dropped = indexName });
                    }

                    default:
                        return ToolResult.Fail($"Acción desconocida: '{action}'.");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error en table_manage_index '{action}' en '{name}'. Intentado: indexName='{indexName}' columns='{columns}' isUnique={isUnique}.", ex);
                throw;
            }
        }
    }
}
