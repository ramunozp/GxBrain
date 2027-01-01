using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Base de datos de la KB: por tabla, cantidad de filas y suma de las huellas SHA1 de cada fila (no
    /// depende del orden e incluye todos los tipos de columna), más los contadores de identidad.
    /// </summary>
    public static class KbDatabaseSnapshot
    {
        public const string Section = "base-de-datos";
        public const string IdentitySection = "base-de-datos-identidades";
        private static readonly GxLogger Log = GxLogger.For(typeof(KbDatabaseSnapshot));

        public const string QuickSection = "base-de-datos-rapida";

        /// <summary>Plazo de cada consulta y de la lectura de una tabla (segundos).</summary>
        public const int CommandSeconds = 20;
        private const int LockMilliseconds = 5000;

        /// <param name="quick">true = la suma la calcula SQL Server (una fila por tabla).</param>
        public static void Read(string connectionString, KbSnapshot snapshot, bool quick)
        {
            var builder = new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = CommandSeconds };
            using (var connection = new SqlConnection(builder.ConnectionString))
            {
                connection.Open();
                // Nunca esperar un bloqueo: si una tabla está tomada, no se pudo leer (= fallo).
                using (var command = Command(connection, "SET LOCK_TIMEOUT " + LockMilliseconds)) command.ExecuteNonQuery();
                var tables = new SortedDictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
                using (var command = Command(connection, KbDatabaseQuery.Columns))
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                    {
                        var name = reader.GetString(0);
                        if (!tables.TryGetValue(name, out var columns))
                            tables[name] = columns = new List<KeyValuePair<string, string>>();
                        columns.Add(new KeyValuePair<string, string>(reader.GetString(1), reader.GetString(2)));
                    }
                if (tables.Count == 0) snapshot.Failures.Add("Base de datos: no se encontró ninguna tabla.");
                foreach (var table in tables)
                {
                    try
                    {
                        if (quick) snapshot.Add(QuickSection, table.Key, QuickTable(connection, table.Key, table.Value));
                        else snapshot.Add(Section, table.Key, Table(connection, table.Key));
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"[probe_rollback] No se pudo leer la tabla {table.Key}: {ex.Message}");
                        snapshot.Failures.Add($"Base de datos: no se pudo leer {table.Key}: {ex.Message}");
                    }
                }

                using (var command = Command(connection, "SELECT OBJECT_NAME(object_id) + '.' + name, CONVERT(nvarchar(40), last_value) FROM sys.identity_columns"))
                {
                    using (var reader = command.ExecuteReader())
                        while (reader.Read())
                            if (!reader.IsDBNull(0))
                                snapshot.Add(IdentitySection, reader.GetString(0), reader.IsDBNull(1) ? "-" : reader.GetString(1));
                }
            }
        }

        private static string Table(SqlConnection connection, string table)
        {
            long rows = 0;
            ulong sum = 0;
            var watch = Stopwatch.StartNew();
            using (var command = Command(connection, "SELECT * FROM " + table))
            using (var sha = SHA1.Create())
            {
                using (var reader = command.ExecuteReader())
                {
                    var values = new object[reader.FieldCount];
                    while (reader.Read())
                    {
                        // CommandTimeout vale por paquete: el plazo de la tabla entera se controla aquí.
                        if (watch.Elapsed.TotalSeconds > CommandSeconds)
                            throw new TimeoutException($"la lectura superó {CommandSeconds} s.");
                        reader.GetValues(values);
                        rows++;
                        unchecked { sum += BitConverter.ToUInt64(sha.ComputeHash(Serialize(values)), 0); }
                    }
                }
            }
            return rows.ToString(CultureInfo.InvariantCulture) + " filas, suma " + sum.ToString("x16");
        }

        private static string QuickTable(SqlConnection connection, string table, IList<KeyValuePair<string, string>> columns)
        {
            using (var command = Command(connection, KbDatabaseQuery.Checksum(table, columns)))
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read()) throw new InvalidOperationException("sin resultado.");
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                return "filas " + values[0] + ", sumas " + string.Join("/", values, 1, values.Length - 1);
            }
        }

        private static SqlCommand Command(SqlConnection connection, string text)
        {
            var command = connection.CreateCommand();
            command.CommandText = text;
            command.CommandTimeout = CommandSeconds;
            return command;
        }

        private static byte[] Serialize(object[] values)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                foreach (var value in values)
                {
                    if (value == null || value is DBNull) { writer.Write(-1); continue; }
                    byte[] bytes = value as byte[]
                        ?? System.Text.Encoding.UTF8.GetBytes(value is DateTime date
                            ? date.ToString("o", CultureInfo.InvariantCulture)
                            : Convert.ToString(value, CultureInfo.InvariantCulture));
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
