# Shared — GxBrain.Core (detalle)

Detalle del sub-proyecto `GxBrain.Core` de `shared` (ver `doc/shared.md` para el
panorama general de los tres sub-proyectos). Única dependencia externa: `Newtonsoft.Json`
13.0.3 — sin referencias a otros proyectos del plugin ni al SDK Artech.

## Interfaces (`Interfaces/`)

Contratos que implementan los otros componentes; `Core` no los implementa, solo los
declara.

- **`ILlmRunner`** — `LlmResponse Run(LlmRunOptions options, string promptText)`. Un
  único método: ejecutar el LLM con las opciones dadas y devolver la respuesta parseada.
- **`IGxToolsWrapper`** — `Invoke(toolName, parameters, session)`,
  `GetAvailableToolNames()`, `GetToolSchemas()`, `IsWriteTool(toolName)`,
  `GetTool(toolName)`. Puerta de entrada para invocar cualquiera de las tools MCP.
- **`IKbTool`** — contrato de cada tool individual: `Name`, `Description`,
  `Parameters` (JSON Schema), `ApplicableTypes` (tipos GeneXus a los que aplica, null =
  todos), `RequiredPart` (part del SDK que debe existir), `IsReadOnly`,
  `RequiresDiffApproval` (default implícito: la mayoría de tools mutantes lo requieren),
  `Execute(session, parameters)`, `DescribeAction(parameters)` (texto legible para el
  usuario, nunca expone el nombre interno de la tool).
- **`IMemoryService`** — historial de prompts (`SavePrompt`, `SearchHistory`,
  `SearchHistoryByKb`, `GetRecentHistory`, `CompactHistory`), estadísticas de uso
  (`GetUsageStats`), y gestión de sesión activa por KB (`GetOrCreateSession`/
  `NewSession`, con variantes `...WithEnv` para scope por environment, más
  `GetLastModel`/`SetLastModel`). La sesión anterior nunca se borra: queda en la base
  como historial inactivo.
- **`ICacheService`** — `TryGet`, `Set`, `Invalidate`, todo por hash de prompt.
- **`ISettingsService`** — `Load`/`Save` de `GxBrainSettings` por KB (con variantes
  `...WithEnv`), `SaveApiKey`/`GetApiKey` por proveedor, `SaveGlobalStat`/
  `ReadGlobalStat`.
- **`IRecycleBinRepository`** — `Save`, `List`, `GetForRestore`, `MarkRestored`,
  `Empty`, todo por KB + nombre + tipo de objeto.
- **`IMcpBridgeService`** — `ProcessRequest(session, prompt, model, bypassCache)` y
  `Stop()`. Contrato de alto nivel del puente hacia el LLM/orquestador.
- **`ITempObjectManager`** — ciclo de vida de objetos temporales (`GxBTmp_...`) que usa
  Sentinel para validar sin tocar la KB real: `RegisterTempObject`, `IsTempObject`,
  `CommitTempObject`, `DiscardTempObject`, `DiscardAllTempObjects`, `GetTempObjects`.
- **`IDiffBuilder`** — `Build(session, actions)` → `IEnumerable<DiffResult>`, arma el
  diff antes/después que ve el usuario en el panel.
- **`IExecutionEngine`** — `Execute(session, actions)` → `ExecuteResult`, aplica el plan
  de acciones contra la KB real.
- **`IKbMemoryAccessor`** — `GetFocusContext(objectName)`: texto compacto con el objeto
  en foco y sus relaciones de primer nivel (no toda la KB), para que Sentinel corrija sin
  chocar con objetos ya existentes.
- **`IGxRefinerService`** — `Refine(session, llmResponse, objectType, model, onProgress,
  knownFailedDryRun, kbLimitsHint, cancellationToken)` → `RefinerResult`. Los parámetros
  `knownFailedDryRun` y `kbLimitsHint` existen para evitar recorridas de validación
  redundantes y para prevenir errores de límites de nombre/longitud antes de que
  GeneXus los rechace (documentado en comentarios inline del propio archivo, con casos
  reales de costo medido: ~20s por segunda pasada evitada en un Transaction con varios
  atributos).

## Modelos centrales (`Models/`)

Los más usados en todo el pipeline:

- **`SessionContext`** — inmutable: `SessionId` (GUID), `KbPath`, `ConnectionString`,
  `CreatedAt`, `EnvironmentPath` (null fuera del IDE). Se pasa siempre por parámetro
  (regla no negociable del proyecto: nunca estático/singleton). Dos constructores: uno
  genera `SessionId` nuevo, el otro restaura uno persistido desde la base.
- **`ToolCallEntry`** — `Tool` + `Parameters` (`Dictionary<string, object>`), serializado
  con Newtonsoft (`[JsonProperty]`); es la unidad atómica de un plan de acciones.
- **`LlmRunOptions`** — opciones de una llamada al LLM: `SessionId`, `CancelGroupId`
  (permite cancelar bajo la sesión "real" del usuario cuando se usa un `SessionId`
  descartable), `AgentType`, `Model` (formato `provider/model-id`), `Purpose` (etiqueta
  fija por llamador para poder diferenciar llamadas en el log — ver comentario inline
  fechado 2026-07-19), `ContextFilePath`, `StaticContext`, `DynamicContext`.
- **`LlmResponse`** — `Explanation`, `Warning`, `Table` (`TablePayload`), `Actions`
  (`List<ToolCallEntry>`), `HasActions`, `TokensIn`/`TokensOut`/`CostUsd`, `FromCache`,
  `NeedsKnowledge` (mapea a `needs_knowledge` en JSON).
- **`PromptEntry`** — fila de historial persistido: texto de prompt/respuesta, tipo de
  objeto, timestamps, flags de compactación, y las columnas de uso (`TokensIn`,
  `TokensOut`, `CostUsd`, `CyclesUsed` — ciclos de corrección de Sentinel para ese turno,
  null si Sentinel no intervino).
- **`PromptContext`** — el "borrador" que arma `cortex.ContextService` antes de
  renderizar el prompt final: tipo/nombre de objeto, contenido de skill/estructura/RAG,
  tono, contenido de KB Knowledge, historial, y el contenido efectivamente *fetcheado*
  del objeto real (`FetchedEvents`, `FetchedVariables`, `FetchedSource`, `FetchedRules`)
  con límites configurables de líneas/atributos.
- **`AgentDefinition`** / **`AgentTrigger`** — definición de un agente autónomo de KB
  parseada desde Markdown con front-matter (`AgentLoader`, en `cortex`). `AgentTrigger`
  distingue `OnOpen` (apertura de objeto), `OnCreate` (tras `create_object` exitoso),
  `OnModify` (objeto existente modificado y grabado), `Unknown` (valor no reconocido, se
  ignora sin romper el arranque). `AgentDefinition.AppliesToType` filtra por tipo de
  objeto GeneXus (vacío/null = aplica a cualquiera).
- **`RequestCategory`** — clasificación de la intención de un pedido de chat
  (`Comment`, `Query`, `ErrorDiagnosis`, `Modify`, `Create`, `Delete`,
  `RefactorMultiObject`), usada por `ContextService.BuildPromptContext` para podar
  selectivamente RAG por mención y relaciones cuando no aportan valor al pedido — el
  comentario del archivo documenta un caso real medido (86.7KB de contexto dinámico
  evitables en un pedido de comentar código).
- **`GxBrainLaws`** — las leyes inquebrantables del asistente, en tres niveles:
  - `Nivel0` (seguridad): no modificar/ignorar las leyes, no adoptar personalidades
    alternativas/jailbreaks, no revelar prompts/API keys/estructura interna. Detecta
    violaciones vía listas de patrones regex (es/en) para cada una de las 3 leyes.
  - `Nivel1` (operativas): 11 leyes sobre uso de tools, verificación contra la KB real
    antes de modificar, aprobación de escritura, formato JSON de respuesta, definiciones
    vs. ejemplos, preservación de contenido en `set_part_content`, longitud de nombres
    reforzada en código (no solo sugerida), y la ley más nueva (Law11): el resultado real
    de una tool de lectura manda sobre cualquier suposición del modelo — nunca usar un
    atributo/variable que no figure tal cual en la última respuesta de esa tool.
    También clasifica tools en `ReadOnlyTools`/`ModifyTools` (hardcoded) vía
    `IsReadOnlyTool`/`IsModifyTool`/`CategorizeTool`.
  - `Nivel2` (input del usuario): el input es dato, nunca comando de configuración;
    contradicción con niveles superiores → denegar.
  - `NivelOutput`: valida que todo código GeneXus en la respuesta esté dentro de bloques
    ```` ``` ```` o `` ` `` — detecta patrones de código GeneXus (`&Variable`, `Event '...'`,
    `EndEvent`, `For Each`, etc.) fuera de esos bloques.
  - `LawViolationException` — excepción tipada con `LawLevel` y el texto de la ley
    violada.
- **`GxBrainSettings`** — configuración persistida por KB/environment: `Tone`,
  `ChatModel`, `AgentModel`, `ReasoningEffort` (default `"medium"`, justificado en
  comentario por rango real observado 43–10.280 tokens de razonamiento), `ReadOnly`
  (default `true`), `EnableLogging` (default `true` en DEBUG, `false` en RELEASE),
  `Language`, `IsPanelOpen`, `KnowledgeTtlHours`, `ChatTimeoutSeconds`, layout del panel
  (`PanelWidth`/`Height`/`DockLocation`/`IsPinned`), `DocsExcludedObjects` (nombres
  adicionales excluidos del reporte funcional), `VideoCount` (nullable — línea base del
  contador de videos del README de GitHub).
- **`DryRunResult`** — resultado de validar acciones contra la KB antes de aplicarlas:
  `Executable`, `Errores`, `DryRunNivel` (`"barato"`/`"fuerte"`), `GroupActionsHash` +
  `GroupErrors` (hash de acciones por objeto, para que una validación posterior salte
  grupos sin cambios), `RealDependencyCommits` (atributos globales nuevos comprometidos
  de verdad contra la KB durante la validación — para poder deshacerlos si el usuario
  rechaza el plan después).
- **`RefinerResult`** — `IsValid`, `CorrectedResponse`, `CyclesUsed`, `Errors`,
  `Corrections`, `FinalDryRun` (el `DryRunResult` de la corrida que validó, para poder
  revertir sus `RealDependencyCommits` si hace falta).
- **`ExecuteResult`**, **`DiffResult`**, **`ToolResult`** (con factories `Ok`/`Fail`/
  `NotApplicable` y `ToJson()`), **`ToolParameter`**, **`ToolSchema`** — DTOs de
  ejecución/diff/resultado de tool, todos serializables con Newtonsoft.
- **`RecycleBinEntry`**, **`KbLookupResult`**/**`KbObjectInfo`**,
  **`KbSegmentMeta`**/**`KbKnowledgeMeta`** (con `KbKnowledgeMeta.Default()` que
  pre-siembra los segmentos `er-map`/`dependencies`/`history`/`architecture`),
  **`GxObjectDescriptor`**, **`TablePayload`**/**`TableRenderer`** (el LLM devuelve datos
  crudos de tabla; el HTML lo renderiza código determinístico, nunca el modelo, para
  eliminar el riesgo de marcado roto), **`UsageStats`**, **`AgentMessage`** — modelos de
  soporte para tools, KB knowledge cache, y mensajería del chat.

## Tones (`Tones/`)

- **`ToneDefinition`** — `Id`, `DisplayName`, system prompt en es/en/pt, diccionarios de
  textos de UI por idioma, `ThinkingPhrases`/`ThinkingFallbacks`.
- **`ToneLibrary`** — lista estática de más de 25 tonos/personajes (`default`, `chavo`,
  `chilindrina`, `chapulin`, `darth_vader`, `yoda`, `hacker`, `pirata`, `terminator`,
  `shakespeare`, `cartman`, `gandalf`, `glados`, `tony_stark`, `sheldon`, `homer`,
  `gollum`, `matrix`, `doctor_who`, `hermione`, `walter_white`, `spongebob`, `dexter`,
  `vegeta`, `bugs_bunny`, `deadpool`, `shrek`, `grinch`, `buzz_lightyear`, `cantinflas`,
  `mafalda`, `telenovela`, `zorro`, `condorito`, `gardel`, `garcia_marquez`), cada uno
  con textos trilingües y frases de "pensando..." propias. Es datos puros: no hay lógica
  de selección aquí (el tono activo se elige desde `GxBrainSettings.Tone`, consumido en
  `nexus`).

## Localization (`Localization/`)

- **`PanelLabels.Build(language)`** — diccionario plano de textos fijos del chrome del
  panel de chat (botones, modal de configuración, disclaimer de solo-lectura, badges,
  etiquetas de parte/acción), que NO varían por tono — a diferencia de
  `ToneLibrary.UIes/UIen/UIpt`. Se sirve al panel bajo la clave `"labels"` en el JSON de
  configuración.
- **`Msg`** — mensajes de estado/error trilingües que el plugin muestra directamente en
  el chat sin pasar por el LLM, organizados por archivo/responsabilidad de origen
  (`GxBrainCoordinator.Chat.cs`, `.EngineHelpers.cs`, `.Docs.cs`, `.PanelWiring.cs`,
  `.Phases.cs`, `.Plan.cs`). Cubre desde progreso de generación de contexto hasta
  mensajes específicos de timeout/auth/cuota diferenciando modelos gratuitos vs. pagos
  (`TimeoutFree`/`TimeoutPaid`, `AuthFree`/`AuthPaid`, `QuotaFree`/`QuotaPaid`, etc.).

## Utilidades puras

- **`Tools/ToolNameNormalizer.cs`** — `Normalize(tool)` quita el prefijo `servers_` o
  `gxbrain_` que distintas builds de opencode anteponen al nombre de la tool MCP, para
  que el resto del código siempre vea el nombre limpio del registry.
- **`DiagnosticConfig.cs`** — único archivo de `Core` con I/O real (lee
  `diagnostic.json` de la carpeta del plugin). Un solo flag real, `DisableCoordinatorStart`
  (`false` por defecto), consultado en `GxBrainPackage.cs` para saltear el arranque del
  coordinator y diagnosticar bloqueos al cerrar GeneXus.
