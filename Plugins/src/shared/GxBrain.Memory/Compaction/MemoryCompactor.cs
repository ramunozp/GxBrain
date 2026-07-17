using System;
using System.Data.SqlClient;
using GxBrain.Logging;
using GxBrain.Memory.SqlServer;

namespace GxBrain.Memory.Compaction
{
    internal class MemoryCompactor
    {
        private static readonly GxLogger Log = GxLogger.For<MemoryCompactor>();

        private const int MaxEntriesBeforeCompact = 100;
        private const int RetainRecentCount = 20;

        private readonly DbConnectionFactory _connFactory;

        internal MemoryCompactor(DbConnectionFactory connFactory)
        {
            _connFactory = connFactory;
        }

        internal void Compact(string sessionId)
        {
            Log.Info($"Iniciando compactación para sesión {sessionId}.");
            try
            {
                int total = CountEntries(sessionId);
                Log.Debug($"Total de entradas antes de compactar: {total}.");

                if (total <= MaxEntriesBeforeCompact)
                {
                    Log.Info($"No se requiere compactación ({total} entradas, límite {MaxEntriesBeforeCompact}).");
                    return;
                }

                // Marca como compactadas las entradas más antiguas que excedan el límite
                const string sql = @"
                    UPDATE gb.GxBrain_PromptHistory
                    SET IsCompacted = 1
                    WHERE SessionId = @sessionId
                      AND Id NOT IN (
                          SELECT TOP (@retain) Id
                          FROM gb.GxBrain_PromptHistory
                          WHERE SessionId = @sessionId
                          ORDER BY CreatedAt DESC
                      )
                      AND IsCompacted = 0";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    cmd.Parameters.AddWithValue("@retain", RetainRecentCount);
                    conn.Open();
                    int affected = cmd.ExecuteNonQuery();
                    Log.Info($"Compactación completada: {affected} entradas marcadas.");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error durante compactación para sesión {sessionId}.", ex);
                throw;
            }
        }

        private int CountEntries(string sessionId)
        {
            try
            {
                const string sql = "SELECT COUNT(*) FROM gb.GxBrain_PromptHistory WHERE SessionId = @sessionId AND IsCompacted = 0";
                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@sessionId", sessionId);
                    conn.Open();
                    return (int)cmd.ExecuteScalar();
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error al contar entradas para sesión {sessionId}.", ex);
                throw;
            }
        }
    }
}
