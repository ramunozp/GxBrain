using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    public class RecycleBinRepository : IRecycleBinRepository
    {
        private static readonly GxLogger Log = GxLogger.For<RecycleBinRepository>();

        private readonly DbConnectionFactory _connFactory;

        public RecycleBinRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("connectionString no puede estar vacío.");
            _connFactory = new DbConnectionFactory(connectionString);
        }

        public void Save(string kbPath, string objectName, string objectType, string xpzBase64)
        {
            Log.Info($"RecycleBin.Save: '{objectType}:{objectName}' KB='{kbPath}'.");
            try
            {
                const string sql = @"
                    INSERT INTO gb.GxBrain_RecycleBin (KbPath, ObjectName, ObjectType, XpzBase64)
                    VALUES (@kbPath, @objectName, @objectType, @xpzBase64)";

                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@kbPath",     kbPath     ?? string.Empty);
                        cmd.Parameters.AddWithValue("@objectName", objectName ?? string.Empty);
                        cmd.Parameters.AddWithValue("@objectType", objectType ?? string.Empty);
                        cmd.Parameters.AddWithValue("@xpzBase64",  xpzBase64  ?? string.Empty);
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("RecycleBin.Save falló.", ex);
                throw;
            }
        }

        public IReadOnlyList<RecycleBinEntry> List(string kbPath)
        {
            Log.Info($"RecycleBin.List KB='{kbPath}'.");
            var result = new List<RecycleBinEntry>();
            try
            {
                const string sql = @"
                    SELECT Id, KbPath, ObjectName, ObjectType, DeletedAt, RestoredAt
                    FROM gb.GxBrain_RecycleBin
                    WHERE KbPath = @kbPath AND RestoredAt IS NULL
                    ORDER BY DeletedAt DESC";

                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@kbPath", kbPath ?? string.Empty);
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                result.Add(new RecycleBinEntry
                                {
                                    Id         = reader.GetInt64(0),
                                    KbPath     = reader.GetString(1),
                                    ObjectName = reader.GetString(2),
                                    ObjectType = reader.GetString(3),
                                    DeletedAt  = reader.GetDateTime(4),
                                    RestoredAt = reader.IsDBNull(5) ? (DateTime?)null : reader.GetDateTime(5)
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("RecycleBin.List falló.", ex);
                throw;
            }
            return result.AsReadOnly();
        }

        public RecycleBinEntry GetForRestore(string kbPath, string objectName, string objectType)
        {
            Log.Info($"RecycleBin.GetForRestore: '{objectType}:{objectName}'.");
            try
            {
                const string sql = @"
                    SELECT TOP 1 Id, KbPath, ObjectName, ObjectType, XpzBase64, DeletedAt
                    FROM gb.GxBrain_RecycleBin
                    WHERE KbPath = @kbPath
                      AND ObjectName = @objectName
                      AND ObjectType = @objectType
                      AND RestoredAt IS NULL
                    ORDER BY DeletedAt DESC";

                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@kbPath",     kbPath     ?? string.Empty);
                        cmd.Parameters.AddWithValue("@objectName", objectName ?? string.Empty);
                        cmd.Parameters.AddWithValue("@objectType", objectType ?? string.Empty);
                        using (var reader = cmd.ExecuteReader())
                        {
                            if (!reader.Read()) return null;
                            return new RecycleBinEntry
                            {
                                Id         = reader.GetInt64(0),
                                KbPath     = reader.GetString(1),
                                ObjectName = reader.GetString(2),
                                ObjectType = reader.GetString(3),
                                XpzBase64  = reader.GetString(4),
                                DeletedAt  = reader.GetDateTime(5)
                            };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("RecycleBin.GetForRestore falló.", ex);
                throw;
            }
        }

        public void MarkRestored(long id)
        {
            Log.Info($"RecycleBin.MarkRestored id={id}.");
            try
            {
                const string sql = @"
                    UPDATE gb.GxBrain_RecycleBin
                    SET RestoredAt = GETUTCDATE()
                    WHERE Id = @id";

                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@id", id);
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("RecycleBin.MarkRestored falló.", ex);
                throw;
            }
        }

        public int Empty(string kbPath)
        {
            Log.Info($"RecycleBin.Empty KB='{kbPath}'.");
            try
            {
                const string sql = @"
                    DELETE FROM gb.GxBrain_RecycleBin
                    WHERE KbPath = @kbPath";

                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@kbPath", kbPath ?? string.Empty);
                        return cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("RecycleBin.Empty falló.", ex);
                throw;
            }
        }
    }
}
