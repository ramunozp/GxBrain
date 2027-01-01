using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Transaction;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// Reglas puras de table_manage_index sobre una Transaction nueva. Su tabla no existe hasta el Save (la
    /// crea la normalización), así que las acciones de índice se comprueban contra la estructura armada en
    /// memoria, sin ejecutar la tool.
    /// </summary>
    public static class InMemoryIndexValidator
    {
        /// <summary>Error: el pedido está mal. Unsupported: hay que comprobarlo con temporales. Ambos null: correcto.</summary>
        public sealed class Result
        {
            public string Error { get; internal set; }
            public string Unsupported { get; internal set; }
        }

        /// <param name="actions">Acciones table_manage_index del grupo, en el orden del plan.</param>
        /// <param name="levelColumns">Por nivel: atributos propios y claves de los niveles superiores.</param>
        /// <param name="attributeExists">El atributo existe en la KB.</param>
        /// <param name="indexOwner">Tabla que ya usa ese nombre de índice, o null.</param>
        public static Result Check(IEnumerable<ToolCallEntry> actions, IList<ICollection<string>> levelColumns,
            Func<string, bool> attributeExists, Func<string, string> indexOwner)
        {
            var errors = new List<string>();
            var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string unsupported = null;
            foreach (var a in actions)
            {
                var operation = Read(a, "action")?.Trim().ToLowerInvariant();
                var name = Read(a, "indexName")?.Trim();
                var columns = Read(a, "columns");
                if (string.Equals(Read(a, "objectType"), "Table", StringComparison.OrdinalIgnoreCase))
                {
                    unsupported = "indice-sobre-tabla";
                    continue;
                }
                var format = IndexRequestValidator.Validate(operation, name, columns);
                if (format != null) { errors.Add(format); continue; }
                if (operation == "list") continue;
                if (operation == "drop")
                {
                    // Solo se conoce lo que crea este plan; los índices automáticos los tiene la tabla real.
                    if (!created.Remove(name)) unsupported = "borra-indice-de-tabla-nueva";
                    continue;
                }

                if (!created.Add(name)) { errors.Add($"El plan crea dos veces el índice '{name}'."); continue; }
                int.TryParse(Read(a, "levelIndex"), out var level);
                if (level < 0 || level >= levelColumns.Count)
                {
                    errors.Add($"Nivel {level} no existe. Total niveles: {levelColumns.Count}.");
                    continue;
                }
                var owner = indexOwner(name.ToUpperInvariant());
                if (owner != null) errors.Add($"Ya existe un índice '{name}' en la tabla '{owner}'. Usa otro nombre.");

                var missing = new List<string>();
                foreach (var column in IndexRequestValidator.ParseColumns(columns))
                {
                    if (levelColumns[level].Contains(column, StringComparer.OrdinalIgnoreCase)) continue;
                    // Puede llegar a la tabla por otra vía (transacción paralela): no es concluyente.
                    if (attributeExists(column)) unsupported = "columna-fuera-del-nivel:" + column;
                    else missing.Add(column);
                }
                if (missing.Count > 0)
                    errors.Add($"Atributos no encontrados en la KB: {string.Join(", ", missing)}.");
            }
            return new Result
            {
                Error = errors.Count > 0 ? string.Join(" ", errors) : null,
                Unsupported = unsupported
            };
        }

        private static string Read(ToolCallEntry a, string key)
        {
            if (a?.Parameters == null || !a.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
    }
}
