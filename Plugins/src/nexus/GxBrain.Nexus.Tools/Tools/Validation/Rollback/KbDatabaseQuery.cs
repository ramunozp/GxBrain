using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// SQL de la suma rápida por tabla: filas, XOR y SUMA de BINARY_CHECKSUM (la suma no anula filas repetidas) y
    /// largo de las columnas que esa función ignora. Puede colisionar: por eso cada bloque se cierra con la foto
    /// completa, que compara el contenido. SHA2 por fila tardaba más de 20 s en EntityVersion; esto, 0,5 s.
    /// </summary>
    public static class KbDatabaseQuery
    {
        public const string Columns =
            "SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + '.' + QUOTENAME(t.name), c.name, ISNULL(TYPE_NAME(c.system_type_id), TYPE_NAME(c.user_type_id)) " +
            "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id ORDER BY 1, c.column_id";

        // BINARY_CHECKSUM ignora estos tipos.
        private static readonly HashSet<string> Ignored = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
            { "text", "ntext", "image", "xml", "sql_variant" };

        public static string Checksum(string table, IList<KeyValuePair<string, string>> columns)
        {
            var sql = new StringBuilder("SELECT COUNT_BIG(*), ");
            if (columns.Any(c => !Ignored.Contains(c.Value ?? "")))
                sql.Append("ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0), ISNULL(SUM(CAST(BINARY_CHECKSUM(*) AS bigint)), 0)");
            else sql.Append("0, 0");
            foreach (var column in columns.Where(c => Ignored.Contains(c.Value ?? "")))
                sql.Append(", ISNULL(SUM(CAST(DATALENGTH([").Append(column.Key.Replace("]", "]]")).Append("]) AS bigint)), 0)");
            return sql.Append(" FROM ").Append(table).ToString();
        }
    }
}
