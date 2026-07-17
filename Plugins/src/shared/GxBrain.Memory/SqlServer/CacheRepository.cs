using System;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    public class CacheRepository : ICacheService
    {
        private static readonly GxLogger Log = GxLogger.For<CacheRepository>();

        private readonly DbConnectionFactory _connFactory;

        public CacheRepository(string connectionString)
        {
            _connFactory = new DbConnectionFactory(connectionString);
        }

        public bool TryGet(string promptHash, out string cachedResponse)
        {
            cachedResponse = null;
            Log.Debug($"Buscando caché para hash {promptHash}.");
            try
            {
                const string sql = @"
                    SELECT ResponseText FROM gb.GxBrain_Cache
                    WHERE PromptHash = @hash AND ExpiresAt > GETUTCDATE()";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@hash", promptHash);
                    conn.Open();
                    var result = cmd.ExecuteScalar();
                    if (result != null && result != DBNull.Value)
                    {
                        cachedResponse = result.ToString();
                        Log.Debug($"Cache HIT para hash {promptHash}.");
                        return true;
                    }
                }

                Log.Debug($"Cache MISS para hash {promptHash}.");
                return false;
            }
            catch (Exception ex)
            {
                Log.Error($"Error al consultar caché para hash {promptHash}.", ex);
                return false;
            }
        }

        public void Set(string promptHash, string response)
        {
            Log.Debug($"Guardando en caché hash {promptHash}.");
            try
            {
                const string sql = @"
                    MERGE gb.GxBrain_Cache AS target
                    USING (SELECT @hash AS PromptHash) AS source
                    ON target.PromptHash = source.PromptHash
                    WHEN MATCHED THEN
                        UPDATE SET ResponseText = @response, ExpiresAt = DATEADD(day, 1, GETUTCDATE())
                    WHEN NOT MATCHED THEN
                        INSERT (PromptHash, ResponseText, CreatedAt, ExpiresAt)
                        VALUES (@hash, @response, GETUTCDATE(), DATEADD(day, 1, GETUTCDATE()));";

                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@hash", promptHash);
                    cmd.Parameters.AddWithValue("@response", response);
                    conn.Open();
                    cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error al guardar en caché hash {promptHash}.", ex);
                throw;
            }
        }

        public void Invalidate(string promptHash)
        {
            Log.Info($"Invalidando caché para hash {promptHash}.");
            try
            {
                const string sql = "DELETE FROM gb.GxBrain_Cache WHERE PromptHash = @hash";
                using (var conn = _connFactory.CreateConnection())
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@hash", promptHash);
                    conn.Open();
                    cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error al invalidar caché para hash {promptHash}.", ex);
                throw;
            }
        }

        public static string ComputeHash(string text)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                return Convert.ToBase64String(bytes);
            }
        }
    }
}
