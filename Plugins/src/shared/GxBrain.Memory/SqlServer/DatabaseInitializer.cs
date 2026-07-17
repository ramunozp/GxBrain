using System;
using System.Data.SqlClient;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    /// <summary>
    /// Crea automáticamente las tablas de GxBrain en SQL Server si no existen.
    /// Se invoca en GxBrainCoordinator.Start() — idempotente, seguro de llamar en cada arranque.
    /// </summary>
    public static class DatabaseInitializer
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(DatabaseInitializer));

        // ── Schema propio 'gb' (de GxBrain) ──────────────────────────────────
        // Todas las tablas viven bajo 'gb', no 'dbo'. Las que ya existían en dbo se
        // migran con ALTER SCHEMA TRANSFER (preserva datos), idempotente.

        private const string CreateSchemaScript = @"
IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'gb')
    EXEC('CREATE SCHEMA gb');";

        // ── Scripts de migración+creación (idempotentes) ────────────────────

        private const string CreatePromptHistoryScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME='GxBrain_PromptHistory')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_PromptHistory')
    ALTER SCHEMA gb TRANSFER dbo.GxBrain_PromptHistory;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME = 'GxBrain_PromptHistory')
BEGIN
    CREATE TABLE gb.GxBrain_PromptHistory (
        Id          BIGINT          IDENTITY(1,1) CONSTRAINT PK_PromptHistory PRIMARY KEY,
        SessionId   NVARCHAR(64)    NOT NULL,
        PromptText  NVARCHAR(MAX)   NOT NULL,
        ResponseText NVARCHAR(MAX)  NOT NULL,
        ObjectType  NVARCHAR(50)    NULL,
        CreatedAt   DATETIME2       NOT NULL DEFAULT GETUTCDATE(),
        IsCompacted BIT             NOT NULL DEFAULT 0,
        TokensIn    INT             NOT NULL DEFAULT 0,
        TokensOut   INT             NOT NULL DEFAULT 0,
        CostUsd     DECIMAL(10,4)   NOT NULL DEFAULT 0,
        CyclesUsed  INT             NULL
    );
    CREATE INDEX IX_PromptHistory_SessionId ON gb.GxBrain_PromptHistory (SessionId, CreatedAt DESC);
END";

        // Estadísticas de uso del LLM (BudgetManager) — agregado a tablas creadas antes de esta versión.
        private const string AddUsageStatsColumnsScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_PromptHistory')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_PromptHistory' AND COLUMN_NAME='TokensIn')
BEGIN
    ALTER TABLE gb.GxBrain_PromptHistory ADD
        TokensIn   INT           NOT NULL CONSTRAINT DF_PromptHistory_TokensIn  DEFAULT 0,
        TokensOut  INT           NOT NULL CONSTRAINT DF_PromptHistory_TokensOut DEFAULT 0,
        CostUsd    DECIMAL(10,4) NOT NULL CONSTRAINT DF_PromptHistory_CostUsd   DEFAULT 0,
        CyclesUsed INT           NULL;
END";

        private const string CreateSessionMemoryScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME='GxBrain_SessionMemory')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_SessionMemory')
    ALTER SCHEMA gb TRANSFER dbo.GxBrain_SessionMemory;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME = 'GxBrain_SessionMemory')
BEGIN
    CREATE TABLE gb.GxBrain_SessionMemory (
        SessionId   NVARCHAR(64)    NOT NULL,
        [Key]       NVARCHAR(200)   NOT NULL,
        Value       NVARCHAR(MAX)   NOT NULL,
        UpdatedAt   DATETIME2       NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT PK_SessionMemory PRIMARY KEY (SessionId, [Key])
    );
END";

        private const string CreateCacheScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME='GxBrain_Cache')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_Cache')
    ALTER SCHEMA gb TRANSFER dbo.GxBrain_Cache;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME = 'GxBrain_Cache')
BEGIN
    CREATE TABLE gb.GxBrain_Cache (
        PromptHash   NVARCHAR(64)   NOT NULL PRIMARY KEY,
        ResponseText NVARCHAR(MAX)  NOT NULL,
        CreatedAt    DATETIME2      NOT NULL DEFAULT GETUTCDATE(),
        ExpiresAt    DATETIME2      NOT NULL
    );
END";

        private const string CreateSettingsScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME='GxBrain_Settings')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_Settings')
    ALTER SCHEMA gb TRANSFER dbo.GxBrain_Settings;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME = 'GxBrain_Settings')
BEGIN
    CREATE TABLE gb.GxBrain_Settings (
        Scope      NVARCHAR(200)  NOT NULL,
        [Key]      NVARCHAR(200)  NOT NULL,
        Value      NVARCHAR(MAX)  NOT NULL,
        UpdatedAt  DATETIME2      NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT PK_GxBrain_Settings PRIMARY KEY (Scope, [Key])
    );
END";

        private const string CreateRecycleBinScript = @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME='GxBrain_RecycleBin')
   AND NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_RecycleBin')
    ALTER SCHEMA gb TRANSFER dbo.GxBrain_RecycleBin;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME = 'GxBrain_RecycleBin')
BEGIN
    CREATE TABLE gb.GxBrain_RecycleBin (
        Id          BIGINT          IDENTITY(1,1) PRIMARY KEY,
        KbPath      NVARCHAR(500)   NOT NULL,
        ObjectName  NVARCHAR(200)   NOT NULL,
        ObjectType  NVARCHAR(50)    NOT NULL,
        XpzBase64   NVARCHAR(MAX)   NOT NULL,
        DeletedAt   DATETIME2       NOT NULL DEFAULT GETUTCDATE(),
        RestoredAt  DATETIME2       NULL
    );
    CREATE INDEX IX_RecycleBin_KbPath ON gb.GxBrain_RecycleBin (KbPath, DeletedAt DESC);
END";

        private const string CreateFtsCatalogScript = @"
IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = 'GxBrainFtsCatalog')
BEGIN
    CREATE FULLTEXT CATALOG GxBrainFtsCatalog WITH ACCENT_SENSITIVITY = OFF AS DEFAULT;
END";

        // El índice Full-Text necesita un KEY INDEX = el índice de la PRIMARY KEY de la tabla. Antes esto
        // exigía el nombre fijo 'PK_PromptHistory', pero las tablas viejas crearon el PK con nombre
        // AUTOGENERADO (PRIMARY KEY inline) → el índice FTS NUNCA se creaba. Ahora se busca el nombre real
        // del PK (is_primary_key=1) y se arma el CREATE con SQL dinámico → funciona para tablas viejas y nuevas.
        public static string FtsIndexScript => @"
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_PromptHistory')
   AND NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID('gb.GxBrain_PromptHistory'))
BEGIN
    DECLARE @pk SYSNAME = (
        SELECT i.name FROM sys.indexes i
        WHERE i.object_id = OBJECT_ID('gb.GxBrain_PromptHistory') AND i.is_primary_key = 1);
    IF @pk IS NOT NULL
    BEGIN
        DECLARE @sql NVARCHAR(MAX) =
            'CREATE FULLTEXT INDEX ON gb.GxBrain_PromptHistory ' +
            '(PromptText LANGUAGE Spanish, ResponseText LANGUAGE Spanish) ' +
            'KEY INDEX ' + QUOTENAME(@pk) + ' ON GxBrainFtsCatalog WITH (STOPLIST = SYSTEM)';
        EXEC sp_executesql @sql;
    END
END";

        // ── Recreación limpia (one-time, versionada) ─────────────────────────
        // Se decidió con el usuario DESCARTAR las tablas viejas y recrear limpio. Para no borrar datos en
        // cada arranque, el borrado se hace UNA sola vez: si la versión guardada es menor a la actual, se
        // dropean todas las tablas gb (y los leftovers dbo) y se recrean; luego se sella la versión.

        private const int CurrentSchemaVersion = 2;

        private const string CreateSchemaVersionScript = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='gb' AND TABLE_NAME='GxBrain_SchemaVersion')
    CREATE TABLE gb.GxBrain_SchemaVersion (Version INT NOT NULL);";

        // Borra el índice FTS primero (una tabla con FTS index no se puede dropear), luego todas las tablas
        // gb y cualquier leftover viejo en dbo. NO toca GxBrain_SchemaVersion (lleva el control de versión).
        public static string WipeScript => @"
IF EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID('gb.GxBrain_PromptHistory'))
    DROP FULLTEXT INDEX ON gb.GxBrain_PromptHistory;

IF OBJECT_ID('gb.GxBrain_PromptHistory','U')  IS NOT NULL DROP TABLE gb.GxBrain_PromptHistory;
IF OBJECT_ID('gb.GxBrain_Cache','U')          IS NOT NULL DROP TABLE gb.GxBrain_Cache;
IF OBJECT_ID('gb.GxBrain_Settings','U')       IS NOT NULL DROP TABLE gb.GxBrain_Settings;
IF OBJECT_ID('gb.GxBrain_SessionMemory','U')  IS NOT NULL DROP TABLE gb.GxBrain_SessionMemory;
IF OBJECT_ID('gb.GxBrain_RecycleBin','U')     IS NOT NULL DROP TABLE gb.GxBrain_RecycleBin;

IF OBJECT_ID('dbo.GxBrain_PromptHistory','U') IS NOT NULL DROP TABLE dbo.GxBrain_PromptHistory;
IF OBJECT_ID('dbo.GxBrain_Cache','U')         IS NOT NULL DROP TABLE dbo.GxBrain_Cache;
IF OBJECT_ID('dbo.GxBrain_Settings','U')      IS NOT NULL DROP TABLE dbo.GxBrain_Settings;
IF OBJECT_ID('dbo.GxBrain_SessionMemory','U') IS NOT NULL DROP TABLE dbo.GxBrain_SessionMemory;
IF OBJECT_ID('dbo.GxBrain_RecycleBin','U')    IS NOT NULL DROP TABLE dbo.GxBrain_RecycleBin;";

        private static int ReadSchemaVersion(SqlConnection conn)
        {
            using (var cmd = new SqlCommand("SELECT TOP 1 Version FROM gb.GxBrain_SchemaVersion ORDER BY Version DESC", conn))
            {
                var v = cmd.ExecuteScalar();
                return (v == null || v == DBNull.Value) ? 0 : Convert.ToInt32(v);
            }
        }

        private static void SetSchemaVersion(SqlConnection conn, int version)
        {
            using (var cmd = new SqlCommand(
                "DELETE FROM gb.GxBrain_SchemaVersion; INSERT INTO gb.GxBrain_SchemaVersion (Version) VALUES (@v);", conn))
            {
                cmd.Parameters.AddWithValue("@v", version);
                cmd.ExecuteNonQuery();
            }
        }

        // ── Punto de entrada público ─────────────────────────────────────────

        public static void EnsureSchema(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                Log.Warn("DatabaseInitializer: connectionString vacío, schema no verificado.");
                return;
            }

            try
            {
                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    Execute(conn, CreateSchemaScript,         "schema gb");
                    Execute(conn, CreateSchemaVersionScript,  "GxBrain_SchemaVersion");

                    // Recreación limpia UNA sola vez: si el esquema guardado es viejo, dropear todo y recrear.
                    int storedVersion = 0;
                    try { storedVersion = ReadSchemaVersion(conn); }
                    catch (Exception ex) { Log.Warn("[DatabaseInitializer] No se pudo leer la versión de esquema: " + ex.Message); }

                    bool recreate = storedVersion < CurrentSchemaVersion;
                    if (recreate)
                    {
                        Log.Warn($"[DatabaseInitializer] Esquema v{storedVersion} < v{CurrentSchemaVersion}: " +
                                 "DESCARTANDO tablas viejas y recreando limpio (one-time, se pierden los datos previos).");
                        Execute(conn, WipeScript, "wipe tablas viejas");
                    }

                    Execute(conn, CreatePromptHistoryScript,  "GxBrain_PromptHistory");
                    Execute(conn, AddUsageStatsColumnsScript, "GxBrain_PromptHistory.UsageStats");
                    Execute(conn, CreateSessionMemoryScript,  "GxBrain_SessionMemory");
                    Execute(conn, CreateSettingsScript,       "GxBrain_Settings");
                    Execute(conn, CreateCacheScript,          "GxBrain_Cache");
                    Execute(conn, CreateRecycleBinScript,     "GxBrain_RecycleBin");

                    if (recreate)
                    {
                        try { SetSchemaVersion(conn, CurrentSchemaVersion); Log.Info($"[DatabaseInitializer] Esquema sellado en v{CurrentSchemaVersion}."); }
                        catch (Exception ex) { Log.Warn("[DatabaseInitializer] No se pudo sellar la versión de esquema: " + ex.Message); }
                    }

                    if (IsFtsInstalled(conn))
                    {
                        Execute(conn, CreateFtsCatalogScript, "FullTextCatalog");
                        Execute(conn, FtsIndexScript,          "FullTextIndex");
                    }
                    else
                    {
                        Log.Warn(@"
╔═══════════════════════════════════════════════════════════════════════════════╗
║  ⚠️  Full-Text Search NO está instalado en SQL Server                        ║
╠═══════════════════════════════════════════════════════════════════════════════╣
║  La búsqueda de historial usará modo difuso (LIKE + SOUNDEX).                ║
║                                                                               ║
║  Para instalar FTS (requiere reinicio de SQL Server):                        ║
║                                                                               ║
║  1. Abrir 'SQL Server Configuration Manager'                                   ║
║  2. SQL Server Services → SQL Server → Restart                               ║
║  3. Ejecutar en SSMS:                                                         ║
║                                                                               ║
║     CREATE FULLTEXT CATALOG GxBrainFtsCatalog                                ║
║         WITH ACCENT_SENSITIVITY = OFF AS DEFAULT;                            ║
║                                                                               ║
║     CREATE FULLTEXT INDEX ON GxBrain_PromptHistory                          ║
║         (PromptText LANGUAGE Spanish, ResponseText LANGUAGE Spanish)         ║
║         KEY INDEX PK_PromptHistory ON GxBrainFtsCatalog                       ║
║         WITH (STOPLIST = SYSTEM);                                             ║
║                                                                               ║
║  Beneficios de FTS:                                                          ║
║  - Búsqueda en lenguaje natural (no solo LIKE '%texto%')                     ║
║  - Ranking por relevancia                                                    ║
║  - Tolerancia a errores de tipeo                                              ║
╚═══════════════════════════════════════════════════════════════════════════════╝");
                    }
                }
                Log.Info("DatabaseInitializer: schema GxBrain verificado/creado correctamente.");
            }
            catch (Exception ex)
            {
                Log.Warn($"DatabaseInitializer: no se pudo inicializar el schema: {ex.Message}");
            }
        }

        private static bool IsFtsInstalled(SqlConnection conn)
        {
            try
            {
                using (var cmd = new SqlCommand("SELECT FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')", conn))
                    return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
            }
            catch (Exception ex)
            {
                Log.Warn("[DatabaseInitializer] No se pudo detectar FTS: " + ex.Message + ". Se asume no instalado.");
                return false;
            }
        }

        private static void Execute(SqlConnection conn, string sql, string tableName)
        {
            try
            {
                using (var cmd = new SqlCommand(sql, conn))
                    cmd.ExecuteNonQuery();
                Log.Debug($"DatabaseInitializer: tabla '{tableName}' verificada.");
            }
            catch (Exception ex)
            {
                Log.Warn($"DatabaseInitializer: error en tabla '{tableName}': {ex.Message}");
            }
        }
    }
}
