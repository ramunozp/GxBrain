-- GxBrain - Schema de Memoria
-- Ejecutar manualmente una sola vez en la base de datos de la KB de GeneXus.

-- Historial de prompts con soporte FTS
CREATE TABLE GxBrain_PromptHistory (
    Id           BIGINT IDENTITY(1,1) PRIMARY KEY,
    SessionId    NVARCHAR(64)  NOT NULL,
    PromptText   NVARCHAR(MAX) NOT NULL,
    ResponseText NVARCHAR(MAX) NULL,
    ObjectType   NVARCHAR(100) NULL,
    CreatedAt    DATETIME2     NOT NULL DEFAULT GETUTCDATE(),
    IsCompacted  BIT           NOT NULL DEFAULT 0,
    TokensIn     INT           NOT NULL DEFAULT 0,
    TokensOut    INT           NOT NULL DEFAULT 0,
    CostUsd      DECIMAL(10,4) NOT NULL DEFAULT 0,
    CyclesUsed   INT           NULL
);

CREATE INDEX IX_PromptHistory_Session ON GxBrain_PromptHistory (SessionId, CreatedAt DESC);

-- Full-Text Search sobre el texto del prompt
CREATE FULLTEXT CATALOG GxBrainFtsCatalog AS DEFAULT;

CREATE FULLTEXT INDEX ON GxBrain_PromptHistory (PromptText)
    KEY INDEX PK__GxBrain_PromptHistory
    ON GxBrainFtsCatalog
    WITH CHANGE_TRACKING AUTO;

-- Memoria de sesión (estado persistido entre sesiones)
CREATE TABLE GxBrain_SessionMemory (
    Id        BIGINT IDENTITY(1,1) PRIMARY KEY,
    SessionId NVARCHAR(64)  NOT NULL,
    Key       NVARCHAR(200) NOT NULL,
    Value     NVARCHAR(MAX) NOT NULL,
    UpdatedAt DATETIME2     NOT NULL DEFAULT GETUTCDATE()
);

CREATE UNIQUE INDEX IX_SessionMemory_Key ON GxBrain_SessionMemory (SessionId, Key);

-- Caché de respuestas LLM (hash SHA-256 del prompt)
CREATE TABLE GxBrain_Cache (
    PromptHash   NVARCHAR(64)  NOT NULL PRIMARY KEY,
    ResponseText NVARCHAR(MAX) NOT NULL,
    CreatedAt    DATETIME2     NOT NULL DEFAULT GETUTCDATE(),
    ExpiresAt    DATETIME2     NOT NULL
);

CREATE INDEX IX_Cache_Expiry ON GxBrain_Cache (ExpiresAt);
