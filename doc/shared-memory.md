# Shared — GxBrain.Memory (detalle)

Detalle del sub-proyecto `GxBrain.Memory` de `shared` (ver `doc/shared.md` para el
panorama general). Referencia `GxBrain.Core` y `GxBrain.Logging`; usa
`System.Data.SqlClient` del framework .NET 4.8 (sin paquete NuGet propio de SQL Server).

## Resolución de la connection string

`GxBrain.Memory` no resuelve la connection string de la KB — la recibe ya armada por
constructor (`DbConnectionFactory(connectionString)`, y cada repositorio la recibe a su
vez del llamador). Quien arma esa cadena es `nexus` (`GxBrainCoordinator`), a partir de
`currentKB.KBStorage.ConnectionString` (SDK Artech) — ver `CLAUDE.md` del proyecto. La
cadena viaja luego encapsulada en `SessionContext.ConnectionString`
(`GxBrain.Core.Models.SessionContext`), que es lo que efectivamente llega hasta cada
repositorio de `Memory` en las llamadas que la necesitan.

## Schema SQL (`gb`)

Todas las tablas de GxBrain viven bajo el schema `gb` (no `dbo`). `DatabaseInitializer`
es responsable de:

1. Crear el schema `gb` si no existe.
2. Migrar tablas viejas que hayan quedado en `dbo` con `ALTER SCHEMA gb TRANSFER
   dbo.<Tabla>` (preserva datos), de forma idempotente.
3. Crear cada tabla si no existe.
4. Control de versión de schema (`gb.GxBrain_SchemaVersion`, constante
   `CurrentSchemaVersion = 2` en el código): si la versión guardada es menor que la
   actual, se ejecuta **una única vez** un `WipeScript` que dropea todas las tablas `gb`
   (y cualquier resabio en `dbo`) antes de recrearlas limpias — decisión tomada
   explícitamente con el usuario para no arrastrar datos de versiones de schema
   anteriores. No se repite en arranques posteriores una vez sellada la versión.
5. Full-Text Search: si `FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')` indica que FTS
   está disponible en la instancia, crea el catálogo `GxBrainFtsCatalog` y el índice FTS
   sobre `PromptText`/`ResponseText` (idioma español). El índice busca dinámicamente el
   nombre real de la primary key (`is_primary_key = 1`) en vez de asumir un nombre fijo,
   porque tablas creadas antes de esta versión tenían el PK autogenerado. Si FTS no está
   instalado, deja un warning detallado en el log con instrucciones de instalación y el
   código sigue funcionando en modo difuso (`LIKE` + `SOUNDEX`/`DIFFERENCE`).

Se invoca desde `GxBrainCoordinator.Start()` — es idempotente y seguro de llamar en cada
arranque del plugin.

### Tablas

| Tabla | Propósito | Repositorio |
|---|---|---|
| `gb.GxBrain_PromptHistory` | Historial de prompts/respuestas por sesión, con columnas de uso del LLM (`TokensIn`, `TokensOut`, `CostUsd`, `CyclesUsed`) y flag `IsCompacted`. Índice `IX_PromptHistory_SessionId` sobre `(SessionId, CreatedAt DESC)`. | `MemoryRepository` |
| `gb.GxBrain_SessionMemory` | Clave/valor por sesión: PK compuesta `(SessionId, Key)`. Usada para trackear la sesión activa por KB (`SessionId='__sessions__'`, `Key='active:'+hash`) y el último modelo usado por sesión (`Key='last_model'`). | `MemoryRepository` |
| `gb.GxBrain_Settings` | Clave/valor por `Scope` (hash MD5 de `kbPath|envPath`, o `"__global__"` para API keys y stats globales). PK compuesta `(Scope, Key)`. | `SettingsRepository` |
| `gb.GxBrain_Cache` | Caché de respuestas del LLM por `PromptHash` (PK), con `ExpiresAt` (1 día desde el `Set`). | `CacheRepository` |
| `gb.GxBrain_RecycleBin` | Objetos GeneXus eliminados, con el XPZ completo en `XpzBase64`, `DeletedAt`/`RestoredAt`. Índice `IX_RecycleBin_KbPath` sobre `(KbPath, DeletedAt DESC)`. | `RecycleBinRepository` |
| `gb.GxBrain_SchemaVersion` | Una sola fila con la versión de schema sellada; controla el wipe-and-recreate one-time. | `DatabaseInitializer` (interno) |

## Repositorios (`SqlServer/`)

- **`DbConnectionFactory`** (`internal`) — única responsabilidad: crear un
  `SqlConnection` nuevo a partir del connection string recibido en el constructor,
  con log de error si falla. Todos los demás repositorios lo instancian internamente
  (no se inyecta como dependencia compartida).

- **`MemoryRepository`** (`IMemoryService`):
  - `SavePrompt` — inserta una fila en `GxBrain_PromptHistory`.
  - `SearchHistory` — búsqueda **híbrida**: combina resultados de `SearchHistoryFts`
    (usa `FREETEXTTABLE`/`CONTAINS`, con manejo explícito de los errores SQL 7601/7630
    para degradar a modo difuso si FTS no está disponible en ese momento) y
    `SearchHistoryFuzzy` (por cada token de la query: `LIKE '%token%'` combinado con
    `DIFFERENCE(...)` ≥ 2, que es la implementación T-SQL de comparación fonética
    SOUNDEX). Ambas listas se combinan con **Reciprocal Rank Fusion** (`MergeByRrf`,
    `k=60`), ponderando FTS al 70% y fuzzy al 30%.
  - `SearchHistoryByKb` — resuelve primero la sesión activa de la KB
    (`GetActiveSessionId`, vía `GxBrain_SessionMemory`) y delega en `SearchHistory`.
  - `GetRecentHistory` — `TOP (@count)` ordenado por `CreatedAt DESC`.
  - `CompactHistory` — delega en `Compaction.MemoryCompactor`.
  - Gestión de sesión: `GetOrCreateSession`/`NewSession` (y variantes `...WithEnv`) usan
    `GxBrain_SessionMemory` con clave `"active:" + MD5(kbPath|envPath)` bajo el
    `SessionId` reservado `"__sessions__"`. `NewSession` siempre genera un GUID nuevo y
    lo persiste — la sesión anterior queda intacta en el historial, nunca se borra.
    Si la persistencia falla (excepción SQL), ambos métodos degradan a un GUID en
    memoria en vez de propagar el error.
  - `GetLastModel`/`SetLastModel` — mismo mecanismo de `GxBrain_SessionMemory`, clave
    `"last_model"`, bajo el `SessionId` real (no el reservado `"__sessions__"`).
  - `GetUsageStats` — agrega `COUNT`, `SUM(TokensIn/TokensOut/CostUsd)` y
    `AVG(CyclesUsed)` sobre `GxBrain_PromptHistory`, opcionalmente filtrado por sesión.
  - `MapEntry` — helper de mapeo `SqlDataReader` → `PromptEntry`; las columnas de uso se
    leen por nombre (`GetOrdinal`) porque su posición ordinal varía entre los 3 `SELECT`
    distintos del archivo (algunos agregan una columna extra de ranking antes).

- **`SettingsRepository`** (`ISettingsService`) — cada campo de `GxBrainSettings` se
  persiste como una fila clave/valor individual bajo el `Scope` de la KB (hash MD5 de
  `kbPath|envPath`); `Load`/`Save` leen/escriben campo por campo con sus propios
  defaults si la clave no existe (ej. `ReasoningEffort` default `"medium"`,
  `ChatTimeoutSeconds` default `300`). Normaliza el valor legado `"auto"` de `language` a
  `"es"` al leer. Las API keys (`SaveApiKey`/`GetApiKey`) y las estadísticas globales
  (`SaveGlobalStat`/`ReadGlobalStat`) usan el scope reservado `"__global__"` con prefijos
  `"apikey:"`/`"stat:"`. La API key se guarda cifrada con DPAPI para la
  cuenta de Windows actual (`ApiKeyProtector`, prefijo `dpapi:`); una clave en texto plano de una
  versión anterior se cifra al leerla.

- **`CacheRepository`** (`ICacheService`) — `TryGet` filtra por `ExpiresAt >
  GETUTCDATE()`; `Set` hace `MERGE` con expiración de 1 día desde la escritura;
  `Invalidate` borra por hash. Expone también `ComputeHash(text)` estático (SHA-256,
  Base64) como utilidad para que el llamador calcule el hash de un prompt.

- **`RecycleBinRepository`** (`IRecycleBinRepository`) — `Save` inserta con el XPZ
  completo; `List` trae las entradas no restauradas de una KB ordenadas por
  `DeletedAt DESC`; `GetForRestore` trae la entrada más reciente no restaurada que
  matchea KB+nombre+tipo; `MarkRestored` marca `RestoredAt`; `Empty` borra todas las
  entradas de una KB (sin filtrar por restauradas).

- **`MemoryCompactor`** (`internal`, en `Compaction/`) — invocado desde
  `MemoryRepository.CompactHistory`. Si una sesión supera `MaxEntriesBeforeCompact = 100`
  filas no compactadas, marca `IsCompacted = 1` en todas menos las
  `RetainRecentCount = 20` más recientes (`ORDER BY CreatedAt DESC`). No borra filas,
  solo las marca — el historial completo queda disponible en la tabla.

## Manejo de errores

Patrón consistente en todo `Memory`: las operaciones de **lectura** (`GetOrCreateSession`,
`GetLastModel`, `Load`, `TryGet`, `ReadGlobalStat`, etc.) atrapan la excepción, loguean
con `Log.Warn`/`Log.Error` y devuelven un valor por defecto seguro (lista vacía, null,
GUID en memoria, `GxBrainSettings` con defaults) para no interrumpir el flujo del chat.
Las operaciones de **escritura** que si fallan comprometen la integridad de un flujo
mayor (`SavePrompt`, `Set` de caché, `RecycleBin.Save`/`GetForRestore`/`MarkRestored`/
`Empty`, `CompactHistory`) relanzan la excepción (`throw;`) después de loguearla, para
que el llamador decida cómo reaccionar.
