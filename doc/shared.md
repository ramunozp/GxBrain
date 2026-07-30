# Shared

Componente base de GxBrain. Vive en `Plugins/src/shared/`. Contiene tres proyectos
`net48` claramente diferenciados: `GxBrain.Core`, `GxBrain.Logging` y `GxBrain.Memory`.

## Responsabilidad

`shared` provee las interfaces, modelos, logging y persistencia SQL Server que el resto
del plugin (`cortex`, `nexus`, `sentinel`) consume. Es la base de la cascada de
dependencias: los otros tres componentes referencian proyectos de `shared`, y `shared`
nunca referencia nada de ellos.

Confirmado revisando los `.csproj`:
- `GxBrain.Core.csproj` solo tiene una dependencia externa: `Newtonsoft.Json` (13.0.3).
  No referencia ningún otro proyecto del plugin ni ensamblados del SDK Artech/GeneXus —
  es la regla "sin dependencias externas de GeneXus" cumplida en la práctica.
- `GxBrain.Logging.csproj` solo depende de `NLog` (5.3.4).
- `GxBrain.Memory.csproj` referencia `GxBrain.Core` y `GxBrain.Logging` (proyectos
  hermanos de `shared`) y usa `System.Data.SqlClient` (ensamblado del framework .NET
  4.8, no un paquete NuGet propio).

Ninguno de los tres `.csproj` de `shared` referencia `GxBrain.Cortex`,
`GxBrain.Nexus.*` ni `GxBrain.Sentinel.*`. En cambio, `GxBrain.Cortex.csproj`,
`GxBrain.Nexus.Tools.csproj`, `GxBrain.Nexus.Panel.csproj`, `GxBrain.Nexus.Plugin.csproj`
y `GxBrain.Sentinel.Refiner.csproj` sí referencian proyectos de `shared` — la dependencia
es unidireccional, tal como establece la arquitectura general del proyecto.

## Estructura por sub-proyecto

### GxBrain.Core

Interfaces, modelos de datos, y algunas utilidades puras (sin estado, sin I/O más allá
de `DiagnosticConfig`). Es, con diferencia, el sub-proyecto más grande de `shared` —
tiene su propio documento de detalle: **`doc/shared-core.md`**.

Resumen de carpetas:
- `Interfaces/` — contratos que implementan `cortex`, `nexus` y `sentinel` (`ILlmRunner`,
  `IGxToolsWrapper`, `IKbTool`, `IMemoryService`, `ICacheService`, `ISettingsService`,
  `IRecycleBinRepository`, `IMcpBridgeService`, `ITempObjectManager`, `IDiffBuilder`,
  `IExecutionEngine`, `IKbMemoryAccessor`, `IGxRefinerService`).
- `Models/` — DTOs y estructuras de datos que cruzan las capas (`SessionContext`,
  `ToolCallEntry`, `LlmRunOptions`, `LlmResponse`, `PromptEntry`, `PromptContext`,
  `AgentDefinition`/`AgentTrigger`, `RequestCategory`, `GxBrainLaws`, `GxBrainSettings`,
  `DryRunResult`, `RefinerResult`, `ExecuteResult`, `DiffResult`, `ToolResult`,
  `ToolParameter`, `ToolSchema`, `RecycleBinEntry`, `KbLookupResult`, `KbObjectInfo`,
  `KbSegmentMeta`, `KbKnowledgeMeta`, `GxObjectDescriptor`, `TablePayload`/`TableRenderer`,
  `UsageStats`, `AgentMessage`).
- `Tones/` — `ToneDefinition` + `ToneLibrary` (biblioteca estática de más de 25
  "personajes" de respuesta del chat, cada uno con system prompt y textos de UI en
  es/en/pt).
- `Localization/` — `PanelLabels` (textos fijos del chrome del panel de chat) y `Msg`
  (mensajes de estado/error que el plugin muestra directamente al usuario, sin pasar por
  el LLM), ambos trilingües es/en/pt.
- `Tools/ToolNameNormalizer.cs` — quita el prefijo (`servers_`/`gxbrain_`) que opencode
  antepone a los nombres de tool MCP.
- `DiagnosticConfig.cs` — lee `diagnostic.json` de la carpeta del plugin y expone un
  único flag real, `DisableCoordinatorStart`, para saltear el arranque del coordinator al
  diagnosticar cierres colgados de GeneXus.

### GxBrain.Logging

Fachada de logging sobre NLog. Dos archivos:

- **`GxLogger.cs`** — clase `GxLogger` con factory estático `For<T>()` / `For(Type)`.
  Cada clase obtiene su propio logger nombrado por `type.FullName`
  (`LogManager.GetLogger(...)`), de acuerdo con la regla del proyecto de "logger por
  clase, no global". Expone `Debug`, `Info`, `Warn`, `Error(message, ex=null)` y
  `Fatal(message, ex=null)` — los dos últimos loguean la excepción cuando se pasa.

- **`NLogConfigurator.cs`** — arma la configuración de NLog en tiempo de ejecución (no
  hay un `NLog.config` estático cargado por convención; el `.csproj` sí declara
  `NLog.config` como `Content` con `CopyToOutputDirectory`, pero la configuración real
  activa la arma este archivo por código):
  - `Initialize(logDirectory)` — configura un único `FileTarget` que escribe en
    `{logDirectory}\GxBrain.${shortdate}.log`, formato
    `${longdate} [${level}] [${logger}] ${message} ${exception}`, rotación diaria con
    hasta 7 archivos de archivo. Se usa antes de tener un environment de KB activo
    (arranque temprano del plugin).
  - `InitializeForKb(kbModelPath)` — agrega un segundo `FileTarget` (`kb_file`) apuntando
    a `{kbModelPath}\web\GxBrain\logs\GxBrain.${shortdate}.log`, y **remueve** el target
    base (`file`) para que, una vez que hay un environment de KB activo, los logs vayan
    únicamente a esa carpeta (nunca la carpeta del plugin). Es idempotente: si el target
    `kb_file` ya existía (reapertura), lo remueve y lo vuelve a crear en vez de
    duplicarlo.
  - `SetEnabled(enabled)` — cambia el nivel mínimo de todas las reglas de logging entre
    `Debug` y `Off` en caliente (usado por el toggle "Enable Logging" de
    `GxBrainSettings`), sin tener que reiniciar el plugin.

### GxBrain.Memory

Persistencia SQL Server: caché de respuestas, historial de prompts, configuración
persistida, papelera de reciclaje de objetos eliminados. Tiene su propio documento de
detalle por la cantidad de repositorios y el schema SQL involucrado:
**`doc/shared-memory.md`**.

Resumen de clases en `SqlServer/`:
- `DbConnectionFactory` — crea `SqlConnection` a partir del connection string recibido
  por constructor; envuelve la creación en try/catch con log.
- `DatabaseInitializer` — crea/migra el schema `gb` completo (`EnsureSchema`), llamado
  una vez al arranque del coordinador.
- `MemoryRepository` (implementa `IMemoryService`) — historial de prompts, búsqueda
  híbrida FTS+fuzzy, gestión de sesión activa por KB, estadísticas de uso del LLM.
- `SettingsRepository` (implementa `ISettingsService`) — `GxBrainSettings` persistidos
  por KB/environment, API keys por proveedor, stats globales.
- `CacheRepository` (implementa `ICacheService`) — caché de respuestas del LLM por hash
  de prompt, con expiración de 1 día.
- `RecycleBinRepository` (implementa `IRecycleBinRepository`) — guarda el XPZ en base64
  de objetos eliminados para poder restaurarlos.

Y en `Compaction/`:
- `MemoryCompactor` (`internal`) — cuando una sesión supera 100 entradas de historial no
  compactadas, marca como compactadas todas menos las 20 más recientes. Invocado desde
  `MemoryRepository.CompactHistory`.

## Cómo lo consumen `cortex`, `nexus` y `sentinel`

Confirmado por referencias de proyecto (`Grep` sobre los `.csproj` de todo `src/`):

- `GxBrain.Cortex.csproj` referencia proyectos de `shared` para construir el contexto
  del prompt: usa los modelos (`PromptContext`, `RequestCategory`, `GxBrainLaws`,
  `AgentDefinition`) y el logging (`GxLogger`).
- `GxBrain.Nexus.Tools.csproj`, `GxBrain.Nexus.Panel.csproj` y
  `GxBrain.Nexus.Plugin.csproj` referencian `shared` extensivamente: `GxBrainCoordinator`
  y las 70+ tools MCP dependen de `SessionContext`, `ToolResult`, `IKbTool`,
  `IGxToolsWrapper`, `ISettingsService`/`SettingsRepository`,
  `IMemoryService`/`MemoryRepository`, `ICacheService`/`CacheRepository`,
  `IRecycleBinRepository`/`RecycleBinRepository`, `GxBrainSettings`, `ToneLibrary`,
  `PanelLabels`, `Msg`, y el logging vía `GxLogger.For<T>()` en cada clase.
- `GxBrain.Sentinel.Refiner.csproj` referencia `shared` para implementar
  `IGxRefinerService`/`IKbMemoryAccessor`, y consume `DryRunResult`, `RefinerResult`,
  `SessionContext`, `ToolCallEntry` y `GxLogger`.

Ninguno de estos tres componentes es referenciado, a su vez, desde ningún `.csproj` de
`shared` — la dependencia es estrictamente unidireccional, `shared` en la base.
