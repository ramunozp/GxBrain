using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    public class SettingsRepository : ISettingsService
    {
        private static readonly GxLogger Log = GxLogger.For<SettingsRepository>();

        private readonly DbConnectionFactory _connFactory;

        public SettingsRepository(string connectionString)
        {
            _connFactory = new DbConnectionFactory(connectionString);
        }

        public GxBrainSettings Load(string kbPath)
        {
            return LoadScoped(kbPath, null);
        }

        public GxBrainSettings LoadWithEnv(string kbPath, string envPath)
        {
            return LoadScoped(kbPath, envPath);
        }

        private GxBrainSettings LoadScoped(string kbPath, string envPath)
        {
            var scope    = KbScope(kbPath, envPath);
            var settings = new GxBrainSettings();
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    settings.Tone               = ReadKey(conn, scope, "tone")                 ?? "default";
                    settings.ChatModel          = ReadKey(conn, scope, "chat_model")           ?? string.Empty;
                    settings.AgentModel         = ReadKey(conn, scope, "agent_model")          ?? string.Empty;
                    var reStr = ReadKey(conn, scope, "reasoning_effort");
                    settings.ReasoningEffort    = string.IsNullOrWhiteSpace(reStr) ? "medium" : reStr;
                    settings.ReadOnly           = ReadKey(conn, scope, "readonly")             != "false";
                    var logStr = ReadKey(conn, scope, "enable_logging");
                    if (logStr != null) settings.EnableLogging = logStr == "true";
                    // "auto" es un valor legado (de cuando existía esa opción en el selector, sin
                    // detección real de idioma) — normalizarlo a español explícito al leerlo.
                    var langStr = ReadKey(conn, scope, "language");
                    settings.Language = string.IsNullOrWhiteSpace(langStr) || langStr == "auto" ? "es" : langStr;
                    settings.IsPanelOpen        = ReadKey(conn, scope, "is_panel_open")        == "true";
                    settings.IsPinned           = ReadKey(conn, scope, "is_pinned")             != "false";
                    var ttlStr = ReadKey(conn, scope, "knowledge_ttl_hours");
                    settings.KnowledgeTtlHours  = int.TryParse(ttlStr, out var ttl) ? ttl : 1;
                    var toStr = ReadKey(conn, scope, "chat_timeout_seconds");
                    settings.ChatTimeoutSeconds = (int.TryParse(toStr, out var to) && to > 0) ? to : 300;
                    var pwStr = ReadKey(conn, scope, "panel_width");
                    settings.PanelWidth = int.TryParse(pwStr, out var pw) ? pw : 0;
                    var phStr = ReadKey(conn, scope, "panel_height");
                    settings.PanelHeight = int.TryParse(phStr, out var ph) ? ph : 0;
                    settings.DockLocation = ReadKey(conn, scope, "dock_location");
                    settings.DocsExcludedObjects = ReadKey(conn, scope, "docs_excluded_objects") ?? "";
                    var vcStr = ReadKey(conn, scope, "video_count");
                    settings.VideoCount = int.TryParse(vcStr, out var vc) ? (int?)vc : null;
                    settings.LastNotifiedVersion = ReadKey(conn, scope, "last_notified_version");
                }
                Log.Info($"[SettingsRepository] Settings cargados para KB='{kbPath}'.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[SettingsRepository] Load falló ({ex.Message}). Retornando defaults.");
            }
            return settings;
        }

        public void Save(string kbPath, GxBrainSettings settings)
        {
            SaveScoped(kbPath, null, settings);
        }

        public void SaveWithEnv(string kbPath, string envPath, GxBrainSettings settings)
        {
            SaveScoped(kbPath, envPath, settings);
        }

        private void SaveScoped(string kbPath, string envPath, GxBrainSettings settings)
        {
            if (settings == null) return;
            var scope = KbScope(kbPath, envPath);
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    UpsertKey(conn, scope, "tone",                settings.Tone       ?? "default");
                    UpsertKey(conn, scope, "chat_model",          settings.ChatModel  ?? string.Empty);
                    UpsertKey(conn, scope, "agent_model",         settings.AgentModel ?? string.Empty);
                    UpsertKey(conn, scope, "reasoning_effort",    settings.ReasoningEffort ?? "medium");
                    UpsertKey(conn, scope, "readonly",            settings.ReadOnly ? "true" : "false");
                    UpsertKey(conn, scope, "enable_logging",     settings.EnableLogging ? "true" : "false");
                    UpsertKey(conn, scope, "language",            settings.Language   ?? "es");
                    UpsertKey(conn, scope, "is_panel_open",       settings.IsPanelOpen ? "true" : "false");
                    UpsertKey(conn, scope, "is_pinned",           settings.IsPinned ? "true" : "false");
                    UpsertKey(conn, scope, "knowledge_ttl_hours", settings.KnowledgeTtlHours.ToString());
                    UpsertKey(conn, scope, "chat_timeout_seconds", settings.ChatTimeoutSeconds.ToString());
                    UpsertKey(conn, scope, "panel_width",         settings.PanelWidth.ToString());
                    UpsertKey(conn, scope, "panel_height",        settings.PanelHeight.ToString());
                    UpsertKey(conn, scope, "dock_location",       settings.DockLocation ?? string.Empty);
                    UpsertKey(conn, scope, "docs_excluded_objects", settings.DocsExcludedObjects ?? string.Empty);
                    if (settings.VideoCount.HasValue)
                        UpsertKey(conn, scope, "video_count", settings.VideoCount.Value.ToString());
                    if (!string.IsNullOrEmpty(settings.LastNotifiedVersion))
                        UpsertKey(conn, scope, "last_notified_version", settings.LastNotifiedVersion);
                }
                Log.Info($"[SettingsRepository] Settings guardados para KB='{kbPath}'.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[SettingsRepository] Save falló: {ex.Message}.");
            }
        }

        // La key se guarda cifrada con DPAPI para la cuenta de Windows actual (ver ApiKeyProtector).
        public void SaveApiKey(string provider, string key)
        {
            if (string.IsNullOrWhiteSpace(provider)) return;
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    UpsertKey(conn, "__global__", "apikey:" + provider.ToLowerInvariant(), ApiKeyProtector.Protect(key));
                }
                Log.Info($"[SettingsRepository] API key guardada para '{provider}'.");
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] SaveApiKey falló: {ex.Message}."); }
        }

        public string GetApiKey(string provider)
        {
            if (string.IsNullOrWhiteSpace(provider)) return null;
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    var dbKey = "apikey:" + provider.ToLowerInvariant();
                    var val = ReadKey(conn, "__global__", dbKey);
                    if (string.IsNullOrEmpty(val)) return null;
                    if (!ApiKeyProtector.IsProtected(val)) EncryptLegacyApiKey(conn, dbKey, val, provider);
                    return ApiKeyProtector.Unprotect(val);
                }
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] GetApiKey falló: {ex.Message}."); return null; }
        }

        // Clave guardada en texto plano por una versión anterior: se cifra en el lugar. Si falla, la clave se sigue usando.
        private static void EncryptLegacyApiKey(SqlConnection conn, string dbKey, string plain, string provider)
        {
            try
            {
                UpsertKey(conn, "__global__", dbKey, ApiKeyProtector.Protect(plain));
                Log.Info($"[SettingsRepository] API key de '{provider}' cifrada (estaba en texto plano).");
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] No se pudo cifrar la API key de '{provider}': {ex.Message}."); }
        }

        public void SaveGlobalStat(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    UpsertKey(conn, "__global__", "stat:" + key, value ?? string.Empty);
                }
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] SaveGlobalStat falló: {ex.Message}."); }
        }

        public string ReadGlobalStat(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    var val = ReadKey(conn, "__global__", "stat:" + key);
                    return string.IsNullOrEmpty(val) ? null : val;
                }
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] ReadGlobalStat falló: {ex.Message}."); return null; }
        }

        public void SaveStat(string kbPath, string key, string value)
        {
            SaveStatScoped(kbPath, null, key, value);
        }

        public void SaveStatWithEnv(string kbPath, string envPath, string key, string value)
        {
            SaveStatScoped(kbPath, envPath, key, value);
        }

        private void SaveStatScoped(string kbPath, string envPath, string key, string value)
        {
            var scope = KbScope(kbPath, envPath);
            try { using (var conn = _connFactory.CreateConnection()) { conn.Open(); UpsertKey(conn, scope, key, value ?? string.Empty); } }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] SaveStat falló: {ex.Message}."); }
        }

        public string ReadStat(string kbPath, string key)
        {
            return ReadStatScoped(kbPath, null, key);
        }

        public string ReadStatWithEnv(string kbPath, string envPath, string key)
        {
            return ReadStatScoped(kbPath, envPath, key);
        }

        private string ReadStatScoped(string kbPath, string envPath, string key)
        {
            var scope = KbScope(kbPath, envPath);
            try { using (var conn = _connFactory.CreateConnection()) { conn.Open(); return ReadKey(conn, scope, key); } }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] ReadStat falló: {ex.Message}."); return null; }
        }

        public void DeleteStatWithEnv(string kbPath, string envPath, string key)
        {
            var scope = KbScope(kbPath, envPath);
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    const string sql = "DELETE FROM gb.GxBrain_Settings WHERE Scope=@scope AND [Key]=@key";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@scope", scope);
                        cmd.Parameters.AddWithValue("@key",   key);
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] DeleteStatWithEnv falló: {ex.Message}."); }
        }

        public IReadOnlyList<string> ReadStatKeysWithPrefixWithEnv(string kbPath, string envPath, string keyPrefix)
        {
            var scope  = KbScope(kbPath, envPath);
            var result = new List<string>();
            try
            {
                using (var conn = _connFactory.CreateConnection())
                {
                    conn.Open();
                    // Bracket-escape de los caracteres especiales de LIKE en SQL Server ('%','_','[') —
                    // el prefijo real (ej. "agent_enabled:") ya trae '_', por eso hace falta escaparlo
                    // para que LIKE lo trate como literal y no como comodín de un solo carácter.
                    var escaped = keyPrefix.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
                    const string sql = "SELECT [Key] FROM gb.GxBrain_Settings WHERE Scope=@scope AND [Key] LIKE @prefix";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@scope",  scope);
                        cmd.Parameters.AddWithValue("@prefix", escaped + "%");
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                                result.Add(reader.GetString(0));
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn($"[SettingsRepository] ReadStatKeysWithPrefixWithEnv falló: {ex.Message}."); }
            return result;
        }

        // ── SQL helpers ───────────────────────────────────────────────────────

        private static string ReadKey(SqlConnection conn, string scope, string key)
        {
            const string sql =
                "SELECT Value FROM gb.GxBrain_Settings WHERE Scope=@scope AND [Key]=@key";
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@scope", scope);
                cmd.Parameters.AddWithValue("@key",   key);
                return cmd.ExecuteScalar() as string;
            }
        }

        private static void UpsertKey(SqlConnection conn, string scope, string key, string value)
        {
            const string sql = @"
                MERGE gb.GxBrain_Settings AS t
                USING (SELECT @scope AS Scope, @key AS [Key], @val AS Value) AS s
                ON t.Scope = s.Scope AND t.[Key] = s.[Key]
                WHEN MATCHED THEN
                    UPDATE SET Value = s.Value, UpdatedAt = GETUTCDATE()
                WHEN NOT MATCHED THEN
                    INSERT (Scope, [Key], Value, UpdatedAt)
                    VALUES (s.Scope, s.[Key], s.Value, GETUTCDATE());";
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@scope", scope);
                cmd.Parameters.AddWithValue("@key",   key);
                cmd.Parameters.AddWithValue("@val",   value);
                cmd.ExecuteNonQuery();
            }
        }

        private static string KbScope(string kbPath, string envPath = null)
        {
            using (var md5 = MD5.Create())
            {
                var input = (kbPath ?? string.Empty) + "|" + (envPath ?? string.Empty);
                var bytes = Encoding.UTF8.GetBytes(input);
                var hash  = md5.ComputeHash(bytes);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
