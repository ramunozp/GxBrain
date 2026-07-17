using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    public class MemoryRepository : IMemoryService
    {
        private static readonly GxLogger Log = GxLogger.For<MemoryRepository>();

        private readonly DbConnectionFactory _connFactory;

        public MemoryRepository(string connectionString)
        {
            _connFactory = new DbConnectionFactory(connectionString);
        }

        public void SavePrompt(string sessionId, PromptEntry entry)
        {
            Log.Info($"Guardando prompt para sesión {sessionId}.");
            try
            {
                const string sql = @"
                    INSERT INTO gb.GxBrain_PromptHistory
                        (SessionId, PromptText, ResponseText, ObjectType, CreatedAt, IsCompacted, TokensIn, TokensOut, CostUsd, CyclesUsed)
                    VALUES (@sessionId, @promptText, @responseText, @objectType, @createdAt, 0, @tokensIn, @tokensOut, @costUsd, @cyclesUsed)";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    cmd.Parameters.AddWithValue("@promptText", entry.PromptText ?? string.Empty);
                    cmd.Parameters.AddWithValue("@responseText", entry.ResponseText ?? string.Empty);
                    cmd.Parameters.AddWithValue("@objectType", (object)entry.ObjectType ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@createdAt", DateTime.UtcNow);
                    cmd.Parameters.AddWithValue("@tokensIn", entry.TokensIn);
                    cmd.Parameters.AddWithValue("@tokensOut", entry.TokensOut);
                    cmd.Parameters.AddWithValue("@costUsd", entry.CostUsd);
                    cmd.Parameters.AddWithValue("@cyclesUsed", (object)entry.CyclesUsed ?? DBNull.Value);
                    conn.Open();
                    cmd.ExecuteNonQuery();
                }

                Log.Info($"Prompt guardado correctamente para sesión {sessionId}.");
            }
            catch (Exception ex)
            {
                Log.Error($"Error al guardar prompt para sesión {sessionId}.", ex);
                throw;
            }
        }

        public IEnumerable<PromptEntry> SearchHistory(string sessionId, string query, int maxResults = 10)
        {
            Log.Info($"Buscando historial híbrido para sesión {sessionId}, query: '{query}'.");
            try
            {
                var ftsResults = SearchHistoryFts(sessionId, query, maxResults);
                var fuzzyResults = SearchHistoryFuzzy(sessionId, query, maxResults);
                var merged = MergeByRrf(ftsResults, fuzzyResults, maxResults, k: 60);
                Log.Info($"Híbrido: FTS={ftsResults.Count} Fuzzy={fuzzyResults.Count} → merged={merged.Count}");
                return merged;
            }
            catch (Exception ex)
            {
                var sqlEx = ex as SqlException;
                if (sqlEx != null && (sqlEx.Number == 7601 || sqlEx.Number == 7630))
                {
                    Log.Warn($"SearchHistory FTS no disponible (SQL error {sqlEx.Number}): {sqlEx.Message}");
                    return SearchHistoryFuzzy(sessionId, query, maxResults);
                }
                Log.Error($"SearchHistory error SQL para sesión {sessionId} [{ex.GetType().Name}]: {ex.Message}", ex);
                return Enumerable.Empty<PromptEntry>();
            }
        }

        public IEnumerable<PromptEntry> SearchHistoryByKb(string kbPath, string query, int maxResults = 3)
        {
            Log.Info($"SearchHistoryByKb: KB='{kbPath}' query='{query}'.");
            try
            {
                var sessionId = GetActiveSessionId(kbPath);
                if (string.IsNullOrEmpty(sessionId))
                {
                    Log.Info($"SearchHistoryByKb: sin sesión activa para KB='{kbPath}'.");
                    return System.Linq.Enumerable.Empty<PromptEntry>();
                }
                return SearchHistory(sessionId, query, maxResults);
            }
            catch (Exception ex)
            {
                Log.Warn($"SearchHistoryByKb error: {ex.Message}");
                return System.Linq.Enumerable.Empty<PromptEntry>();
            }
        }

        private string GetActiveSessionId(string kbPath)
        {
            var key = SessionKey(kbPath);
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    const string sql = "SELECT Value FROM gb.GxBrain_SessionMemory WHERE SessionId='__sessions__' AND [Key]=@key";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@key", key);
                        return cmd.ExecuteScalar() as string;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"GetActiveSessionId error: {ex.Message}");
                return null;
            }
        }

        private List<PromptEntry> SearchHistoryFts(string sessionId, string query, int maxResults)
        {
            const string sql = @"
                SELECT TOP (@maxResults) Id, SessionId, PromptText, ResponseText, ObjectType, CreatedAt, IsCompacted,
                       TokensIn, TokensOut, CostUsd, CyclesUsed,
                       CASE WHEN KEY_TBL.RANK IS NOT NULL THEN KEY_TBL.RANK ELSE 0 END AS FtsRank
                FROM gb.GxBrain_PromptHistory ph
                LEFT JOIN FREETEXTTABLE(gb.GxBrain_PromptHistory, (PromptText, ResponseText), @query, 10) AS KEY_TBL
                    ON ph.Id = KEY_TBL.[KEY]
                WHERE ph.SessionId = @sessionId
                  AND (CONTAINS((PromptText, ResponseText), @query)
                       OR KEY_TBL.[KEY] IS NOT NULL)
                ORDER BY FtsRank DESC, CreatedAt DESC";

            var results = new List<PromptEntry>();
            using (var conn = _connFactory.CreateConnection())
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@sessionId", sessionId);
                cmd.Parameters.AddWithValue("@query", query);
                cmd.Parameters.AddWithValue("@maxResults", maxResults);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        results.Add(MapEntry(reader));
            }
            return results;
        }

        private List<PromptEntry> SearchHistoryFuzzy(string sessionId, string query, int maxResults)
        {
            var tokens = query.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return new List<PromptEntry>();

            var results = new Dictionary<long, PromptEntry>();
            foreach (var token in tokens)
            {
                var likePattern = "%" + token + "%";
                var soundexQuery = GetSoundex(token);

                const string sql = @"
                    SELECT TOP (@maxResults) Id, SessionId, PromptText, ResponseText, ObjectType, CreatedAt, IsCompacted,
                           TokensIn, TokensOut, CostUsd, CyclesUsed,
                           DIFFERENCE(PromptText, @token) + DIFFERENCE(ResponseText, @token) AS FuzzyScore
                    FROM gb.GxBrain_PromptHistory
                    WHERE SessionId = @sessionId
                      AND (PromptText LIKE @pattern OR ResponseText LIKE @pattern
                           OR DIFFERENCE(PromptText, @token) >= 2
                           OR DIFFERENCE(ResponseText, @token) >= 2)
                    ORDER BY FuzzyScore DESC, CreatedAt DESC";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    cmd.Parameters.AddWithValue("@token", token);
                    cmd.Parameters.AddWithValue("@pattern", likePattern);
                    cmd.Parameters.AddWithValue("@maxResults", maxResults);
                    conn.Open();
                    using (var reader = cmd.ExecuteReader())
                        while (reader.Read())
                        {
                            var entry = MapEntry(reader);
                            if (!results.ContainsKey(entry.Id))
                                results[entry.Id] = entry;
                        }
                }
            }
            return results.Values.ToList();
        }

        private List<PromptEntry> MergeByRrf(List<PromptEntry> ftsList, List<PromptEntry> fuzzyList, int maxResults, int k = 60)
        {
            var scores = new Dictionary<long, double>();
            for (int i = 0; i < ftsList.Count; i++)
            {
                var id = ftsList[i].Id;
                var rrf = 1.0 / (k + i + 1);
                scores[id] = scores.ContainsKey(id) ? scores[id] + 0.7 * rrf : 0.7 * rrf;
            }
            for (int i = 0; i < fuzzyList.Count; i++)
            {
                var id = fuzzyList[i].Id;
                var rrf = 1.0 / (k + i + 1);
                scores[id] = scores.ContainsKey(id) ? scores[id] + 0.3 * rrf : 0.3 * rrf;
            }
            var merged = new List<PromptEntry>();
            var ftsDict = ftsList.ToDictionary(e => e.Id);
            var fuzzyDict = fuzzyList.ToDictionary(e => e.Id);
            foreach (var kvp in scores.OrderByDescending(x => x.Value).Take(maxResults))
            {
                if (ftsDict.TryGetValue(kvp.Key, out var ftsEntry))
                    merged.Add(ftsEntry);
                else if (fuzzyDict.TryGetValue(kvp.Key, out var fuzzyEntry))
                    merged.Add(fuzzyEntry);
            }
            return merged;
        }

        private static string GetSoundex(string input)
        {
            if (string.IsNullOrEmpty(input)) return "0000";
            var upper = input.ToUpperInvariant();
            var sb = new System.Text.StringBuilder();
            sb.Append(upper[0]);
            for (int i = 1; i < upper.Length && sb.Length < 4; i++)
            {
                var c = upper[i];
                if ("AEIOUYHW".IndexOf(c) >= 0) continue;
                var code = SoundexCode(upper[i - 1]);
                if (code != SoundexCode(c) && sb.Length > 1)
                    sb.Append(code);
                else if (sb.Length == 1 && code != SoundexCode(upper[0]))
                    sb.Append(code);
            }
            while (sb.Length < 4) sb.Append('0');
            return sb.ToString();
        }

        private static char SoundexCode(char c)
        {
            switch (c)
            {
                case 'B': case 'F': case 'P': case 'V': return '1';
                case 'C': case 'G': case 'J': case 'K': case 'Q': case 'S': case 'X': case 'Z': return '2';
                case 'D': case 'T': return '3';
                case 'L': return '4';
                case 'M': case 'N': return '5';
                case 'R': return '6';
                default: return '0';
            }
        }

        public IEnumerable<PromptEntry> GetRecentHistory(string sessionId, int count = 20)
        {
            Log.Debug($"Obteniendo {count} entradas recientes para sesión {sessionId}.");
            var results = new List<PromptEntry>();
            try
            {
                const string sql = @"
                    SELECT TOP (@count) Id, SessionId, PromptText, ResponseText, ObjectType, CreatedAt, IsCompacted,
                           TokensIn, TokensOut, CostUsd, CyclesUsed
                    FROM gb.GxBrain_PromptHistory
                    WHERE SessionId = @sessionId
                    ORDER BY CreatedAt DESC";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    cmd.Parameters.AddWithValue("@count", count);
                    conn.Open();
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                            results.Add(MapEntry(reader));
                    }
                }

                return results;
            }
            catch (Exception ex)
            {
                Log.Error($"Error al obtener historial reciente para sesión {sessionId}.", ex);
                throw;
            }
        }

        public void CompactHistory(string sessionId)
        {
            Log.Info($"Compactando historial para sesión {sessionId}.");
            try
            {
                var compactor = new Compaction.MemoryCompactor(_connFactory);
                compactor.Compact(sessionId);
                Log.Info($"Compactación completada para sesión {sessionId}.");
            }
            catch (Exception ex)
            {
                Log.Error($"Error durante compactación para sesión {sessionId}.", ex);
                throw;
            }
        }

        // ── Gestión de sesiones ───────────────────────────────────────────────
        //
        // Usa gb.GxBrain_SessionMemory con SessionId='__sessions__' y
        // Key = 'active:' + Hash(kbPath) para trackear la sesión activa por KB.
        // La sesión anterior queda intacta en gb.GxBrain_PromptHistory.

        public string GetOrCreateSession(string kbPath)
        {
            return GetOrCreateSessionCore(kbPath, null);
        }

        public string GetOrCreateSessionWithEnv(string kbPath, string envPath)
        {
            return GetOrCreateSessionCore(kbPath, envPath);
        }

        private string GetOrCreateSessionCore(string kbPath, string envPath)
        {
            var key = SessionKey(kbPath, envPath);
            Log.Info($"GetOrCreateSession: KB='{kbPath}' env='{envPath}' key='{key}'.");
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();

                    // Intentar leer sesión activa existente
                    const string selectSql =
                        "SELECT Value FROM gb.GxBrain_SessionMemory " +
                        "WHERE SessionId = '__sessions__' AND [Key] = @key";
                    using (var cmd = new SqlCommand(selectSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@key", key);
                        var existing = cmd.ExecuteScalar() as string;
                        if (!string.IsNullOrWhiteSpace(existing))
                        {
                            Log.Info($"Sesión activa encontrada: {existing}.");
                            return existing;
                        }
                    }

                    // No existe — crear nueva
                    var newId = Guid.NewGuid().ToString("N");
                    UpsertSessionMeta(conn, key, newId);
                    Log.Info($"Nueva sesión creada: {newId}.");
                    return newId;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"GetOrCreateSession falló ({ex.Message}). Usando UUID temporal.");
                return Guid.NewGuid().ToString("N");
            }
        }

        public string NewSession(string kbPath)
        {
            return NewSessionCore(kbPath, null);
        }

        public string NewSessionWithEnv(string kbPath, string envPath)
        {
            return NewSessionCore(kbPath, envPath);
        }

        private string NewSessionCore(string kbPath, string envPath)
        {
            var key   = SessionKey(kbPath, envPath);
            var newId = Guid.NewGuid().ToString("N");
            Log.Info($"NewSession: KB='{kbPath}' env='{envPath}' → nueva sesión {newId} (anterior queda en historial).");
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    UpsertSessionMeta(conn, key, newId);
                }
                Log.Info($"Sesión activa actualizada a {newId}.");
            }
            catch (Exception ex)
            {
                Log.Warn($"NewSession: no se pudo persistir ({ex.Message}). Se usa en memoria.");
            }
            return newId;
        }

        public string GetLastModel(string sessionId)
        {
            Log.Debug($"GetLastModel para sesión {sessionId}.");
            try
            {
                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(
                    "SELECT Value FROM gb.GxBrain_SessionMemory " +
                    "WHERE SessionId = @sid AND [Key] = 'last_model'", conn))
                {
                    cmd.Parameters.AddWithValue("@sid", sessionId);
                    conn.Open();
                    return cmd.ExecuteScalar() as string;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"GetLastModel falló: {ex.Message}.");
                return null;
            }
        }

        public void SetLastModel(string sessionId, string model)
        {
            Log.Info($"SetLastModel: sesión={sessionId} modelo='{model}'.");
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    UpsertSessionMeta(conn, key: "last_model", value: model, sessionId: sessionId);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"SetLastModel falló: {ex.Message}.");
            }
        }

        // ── Helpers internos ──────────────────────────────────────────────────

        private static void UpsertSessionMeta(SqlConnection conn,
            string key, string value, string sessionId = "__sessions__")
        {
            const string mergeSql = @"
                MERGE gb.GxBrain_SessionMemory AS t
                USING (SELECT @sid AS SessionId, @key AS [Key], @val AS Value) AS s
                ON t.SessionId = s.SessionId AND t.[Key] = s.[Key]
                WHEN MATCHED THEN
                    UPDATE SET Value = s.Value, UpdatedAt = GETUTCDATE()
                WHEN NOT MATCHED THEN
                    INSERT (SessionId, [Key], Value, UpdatedAt)
                    VALUES (s.SessionId, s.[Key], s.Value, GETUTCDATE());";

            using (var cmd = new SqlCommand(mergeSql, conn))
            {
                cmd.Parameters.AddWithValue("@sid", sessionId);
                cmd.Parameters.AddWithValue("@key", key);
                cmd.Parameters.AddWithValue("@val", value);
                cmd.ExecuteNonQuery();
            }
        }

        private static string SessionKey(string kbPath, string envPath = null)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var input = (kbPath ?? string.Empty) + "|" + (envPath ?? string.Empty);
                var bytes = System.Text.Encoding.UTF8.GetBytes(input);
                var hash  = md5.ComputeHash(bytes);
                return "active:" + BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static PromptEntry MapEntry(SqlDataReader reader)
        {
            var entry = new PromptEntry
            {
                Id = reader.GetInt64(0),
                SessionId = reader.GetString(1),
                PromptText = reader.GetString(2),
                ResponseText = reader.IsDBNull(3) ? null : reader.GetString(3),
                ObjectType = reader.IsDBNull(4) ? null : reader.GetString(4),
                CreatedAt = reader.GetDateTime(5),
                IsCompacted = reader.GetBoolean(6)
            };

            // Columnas de uso: lookup por nombre — su posición ordinal varía entre los 3 SELECT
            // de este archivo (algunos agregan una columna extra de ranking antes que estas).
            int idxTokensIn = reader.GetOrdinal("TokensIn");
            entry.TokensIn = reader.IsDBNull(idxTokensIn) ? 0 : reader.GetInt32(idxTokensIn);
            int idxTokensOut = reader.GetOrdinal("TokensOut");
            entry.TokensOut = reader.IsDBNull(idxTokensOut) ? 0 : reader.GetInt32(idxTokensOut);
            int idxCostUsd = reader.GetOrdinal("CostUsd");
            entry.CostUsd = reader.IsDBNull(idxCostUsd) ? 0m : reader.GetDecimal(idxCostUsd);
            int idxCycles = reader.GetOrdinal("CyclesUsed");
            entry.CyclesUsed = reader.IsDBNull(idxCycles) ? (int?)null : reader.GetInt32(idxCycles);

            return entry;
        }

        public UsageStats GetUsageStats(string sessionId = null)
        {
            Log.Debug("Calculando estadísticas de uso" + (string.IsNullOrEmpty(sessionId) ? " (toda la KB)." : $" para sesión {sessionId}."));
            try
            {
                var sql = @"
                    SELECT COUNT(*) AS PromptCount,
                           ISNULL(SUM(TokensIn), 0) AS TokensInSum,
                           ISNULL(SUM(TokensOut), 0) AS TokensOutSum,
                           ISNULL(SUM(CostUsd), 0) AS CostUsdSum,
                           AVG(CAST(CyclesUsed AS FLOAT)) AS AvgCycles
                    FROM gb.GxBrain_PromptHistory" +
                    (string.IsNullOrEmpty(sessionId) ? "" : " WHERE SessionId = @sessionId");

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    if (!string.IsNullOrEmpty(sessionId)) cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    conn.Open();
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new UsageStats
                            {
                                PromptCount = reader.GetInt32(0),
                                TokensIn = reader.IsDBNull(1) ? 0 : Convert.ToInt64(reader.GetValue(1)),
                                TokensOut = reader.IsDBNull(2) ? 0 : Convert.ToInt64(reader.GetValue(2)),
                                CostUsd = reader.IsDBNull(3) ? 0m : reader.GetDecimal(3),
                                AvgCyclesUsed = reader.IsDBNull(4) ? 0 : reader.GetDouble(4)
                            };
                        }
                    }
                }
                return new UsageStats();
            }
            catch (Exception ex)
            {
                Log.Error("Error al calcular estadísticas de uso.", ex);
                throw;
            }
        }
    }
}
