# nexus-plugin (GxBrain.Nexus.Plugin)

Contiene el coordinador central del plugin y todo el pipeline MCP de ejecución de escrituras. Es el proyecto que conecta el panel/terminal con `cortex`, el LLM (opencode) y `sentinel`, y el único que finalmente escribe en la KB real.

## GxBrainCoordinator — partial class por responsabilidad

El coordinador está dividido en archivos `GxBrainCoordinator.*.cs` dentro del mismo namespace, cada uno con una responsabilidad concreta:

- **`GxBrainCoordinator.cs`** — declaración de campos y estado compartido por todas las partes: pipeline de escritura, manejo de multi-fase, historial/caché, settings, batch de escrituras.
- **`GxBrainCoordinator.Lifecycle.cs`** — `Start()`/`Stop()`/`Dispose()`. Orquesta el arranque completo (`EnsureSettings → BuildToolLists → StartHttpServer → InitAgentEngine → EnsureContextBuildStarted → WirePendingIePanel`), escribe el archivo de puerto MCP (`WriteMcpPortFile`), acumula/persiste stats de tokens y costo, y dispara en background el chequeo de avisos de GitHub.
- **`GxBrainCoordinator.Chat.cs`** — `ProcessPrompt(prompt, sessionIdOverride)`, el corazón del turno de chat. Maneja comandos especiales (`/nocache`, `/autoaccept`, `/refresh`, `/docs`), caché de respuestas, detección de solicitudes multi-fase (`PhaseDetector.ShouldUsePhases`), el Paso 0 de leyes (`GxBrainLaws.Nivel0.ContainsViolation`), arma el envelope vía `cortex`, invoca al LLM (`OpenCodeHttpClient.Run`), resuelve el plan de acciones y guarda historial. También dispara `FireBackgroundTurnSummary` (resumen de continuidad) y `ClassifyRequestIntent` (clasificación en 7 categorías usada para podar el contexto).
- **`GxBrainCoordinator.Plan.cs`** — handlers de cara al MCP/terminal: `ValidatePlanForTerminal`, `ApplyPlanForTerminal`, `ProposePhasesForTerminal`, `ConfirmPhasesForTerminal`, `GetPhaseStatusForTerminal`, `AbortPhasesForTerminal`. Aquí se decide, a nivel de mensaje hacia el LLM, la regla CREATE-sin-diff/MODIFY-con-diff, y la auto-detección de fases (2+ objetos en `validate_plan` dispara el modo fases).
- **`GxBrainCoordinator.Plan.Apply.cs`** — mecánica real de aplicar un plan ya aprobado: `ApplyPlanCore` (CREATE se ejecuta directo; MODIFY/DELETE se agrupan por objeto y llaman a `ShowDiffBlocking`), `ShowDiffBlocking` (abre `GxBrainDiffPanel` y bloquea con `ManualResetEventSlim` hasta que el usuario aprueba o rechaza), `ExecuteReadsKeepWrites` (filtra lecturas que el LLM colocó por error dentro de un plan de escritura).
- **`GxBrainCoordinator.Approve.cs`** — `HandleApprove`, el camino de aprobación desde el botón del chat (distinto del `ApplyPlanForTerminal`), con el mismo criterio CREATE-directo vs. diff-por-objeto.
- **`GxBrainCoordinator.Agents.cs`** — motor de agentes autónomos de KB (`AgentLoader`, triggers `OnOpen/OnModify/OnCreate`), suscrito a eventos del `DocumentManager` del SDK Artech. Regla dura: un agente nunca aplica código activo — todo lo propuesto se inserta comentado (`ConvertAgentActionsToCommentedSuggestions`, tag `GxBrain Agente:`).
- **`GxBrainCoordinator.OpenCode.cs`** — `StartHttpServer` (arranca `McpHttpServer` y prepara `OpenCodeServeRunner`/`OpenCodeHttpClient`/`SentinelSvc`), `ComputeServePort`, `ComputePort`, `EnsureOpencodeConfig` (escribe `opencode.json` con el MCP remoto más los agentes `phase-decompose`/`build`/`kb-agent`), `WriteAgentInstructions` (genera `GXBRAIN_COMMON.md` con las reglas obligatorias para el LLM), y manejo de claves de autenticación de opencode.
- **`GxBrainCoordinator.PanelWiring.cs`** — `WireIePanel`: el switch completo de mensajes JS→C# (`init`, `sendPrompt`, `setModel`, `confirmPlan`, `cancelPlan`, `stopPrompt`, `confirmPhasePlan`, `confirmDocsSections`, `saveApiKey`, `newSession`, etc.) y `EnsureContextBuildStarted` (arranca `ContextService` en background).
- **`GxBrainCoordinator.PhaseValidation.cs`** — chequeos contra la KB real: `PhaseActionsMissingCreate` (bloquea planes que tocan objetos inexistentes sin crearlos en el mismo plan), `CheckObjectsExistInKb`, `TryOpenAffectedObjects`, `BuildToolLists`.
- **`GxBrainCoordinator.Phases.cs`** — lógica central de fases: `HandleConfirmPhasePlan`, `FilterActionsToCurrentPhase`, `TryAdvancePhaseAfterApply` (avanza o aborta el orquestador), `SweepResidualTempObjects` (limpia objetos temporales `GxBTmp_` huérfanos), `RollbackPendingRealDependencyCommits`, `ExecuteNextPhase` (ejecuta cada fase en una sesión opencode aislada), `DecomposeIntoPhases` (LLM liviano que arma el plan de fases), `BuildCleanPlanExplanation`.
- **`GxBrainCoordinator.Docs.cs`** — pipeline de documentación: detección de `/docs`, picker de secciones, `StartDocumentationPipeline`/`RunDocsPipelineForTerminal`, `ComputeKnowledgePath`.
- **`GxBrainCoordinator.History.cs`, `.Plan.Cache.cs`, `.Plan.Describe.cs`, `.Settings.cs`, `.UiDispatch.cs`, `.EngineHelpers.cs`** — historial persistente, caché de planes, descripción legible de acciones para el usuario, settings del chat, despacho al hilo de UI y helpers de validación del motor, respectivamente (nombres consistentes con su contenido, no revisados archivo por archivo en el mismo nivel de detalle que los anteriores).

## Pipeline MCP (`Mcp/`)

Estructura de carpetas: `Mcp/Protocol` (mensajes JSON-RPC), `Mcp/Execution` (`ExecutionEngine`, `PhaseOrchestrator`, `PhaseDetector`, `PhaseDefinition`, `RollbackManager`, `RollbackEntry`), `Mcp/Diff` (`DiffBuilder` más partials de lectura/render), `Mcp/Runner` (`OpenCodeHttpClient` y sus partials, `OpenCodeServeRunner`), `Mcp/Services` (`TempObjectManager`), `Mcp/GxToolsWrapper.cs`, `Mcp/McpHttpServer.cs` (más un partial de `ToolSchemas`).

### McpHttpServer

`HttpListener` en el puerto MCP (ver cálculo de puertos en `nexus.md`). `POST /` recibe JSON-RPC (`initialize`, `tools/list`, `tools/call`, `notifications/*`); `GET /` devuelve 405 (Streamable HTTP, sin SSE). `POST /context/prompt` expone el envelope de `cortex` directamente. El header `X-GxBrain-Origin` (`chat` o `terminal`, este último puesto por `GxBrain.Nexus.Connect`) identifica el origen de la llamada.

Tools "sintéticas" del propio pipeline (`get_context`, `validate_plan`, `apply_plan`, `propose_phases`, `confirm_phases`, `get_phase_status`, `abort_phases`, `generate_kb_report`) se resuelven por delegado hacia el `GxBrainCoordinator`. Las tools reales de solo lectura van directo a `IGxToolsWrapper.Invoke`; las de escritura se rutean por `_writeExecutor` (`ExecuteWriteAction`).

### Pipeline de escritura

`DryRunEngine` (de `sentinel`) → `ExecutionEngine.Execute` → si falla, `RollbackManager.RollbackToCheckpoint`.

`ExecutionEngine` construye una `RollbackEntry` (la operación inversa) por cada acción **antes** de ejecutarla, reintenta una vez ante un fallo técnico, y revierte al checkpoint local si el fallo persiste. Comparte la misma instancia de `RollbackManager` que `PhaseOrchestrator` — tener instancias separadas fue un bug real y catastrófico documentado en el propio código, donde el sistema reportaba "se revirtieron N fases" sin haber revertido nada.

### DiffBuilder

`Build(session, actions)` resuelve, por cada acción, el `partName` afectado (mapa fijo tool→part) y arma el before/after leyendo el estado real vía tools de lectura, acumulando cambios sobre la misma part si hay varias acciones seguidas sobre el mismo objeto. Las acciones `create_object`/`create_datastore`/similares generan un diff con `ContentBefore` vacío (no hay "antes"). La decisión de mostrar diff o no (CREATE vs. MODIFY/DELETE) se toma en el Coordinator (`ApplyPlanCore`/`HandleApprove`), no en `DiffBuilder` — este último simplemente arma diffs para todo lo que no sea un create/delete puro sin part.

### PhaseOrchestrator

Máquina de estados con lock. `StartPhases` genera un `RunId` único por corrida; `CurrentPhase`/`AdvanceToNextPhase`/`MarkPhaseApplied` avanzan el estado; `RollbackAllPhases` usa el `RollbackManager` compartido con `ExecutionEngine` (con log de alarma si el contador de entradas es 0 pero había fases aplicadas); `Abort` cierra sin rollback para los casos donde nada se llegó a escribir.

### OpenCodeServeRunner vs. OpenCodeHttpClient

- **`OpenCodeServeRunner`** administra el proceso: `Process.Start("opencode.exe", "serve --port N")`, usa un Win32 Job Object para matar el árbol de procesos al cerrar GeneXus, y detecta el puerto real vía `netstat`.
- **`OpenCodeHttpClient`** le habla por HTTP (`POST /session/{id}/message`), maneja el mapeo de sesiones GxBrain↔opencode (persistido en `opencode_sessions.json`), inyecta contexto estático/dinámico vía `noReply`, hace reset adaptativo de sesión, y expone `BeginTurn`/`EndTurn`/`CancelRun`/`KillAndRestartServe` para cancelación.

## GxBrain.Nexus.Connect

Ejecutable CLI standalone, un único `Program.cs`, pensado para correr desde la carpeta `web/GxBrain` de una KB. Comandos: `connect` (default), `disconnect`, `--help`. Lee `mcp_port.txt` del directorio actual (`ResolvePort`) y escribe/actualiza el `opencode.json` local, agregando una entrada MCP remota:

```json
"gxbrain": { "type": "remote", "url": "http://localhost:{port}", "headers": { "X-GxBrain-Origin": "terminal" } }
```

Este header es el mecanismo real por el cual `McpHttpServer` distingue conexiones desde terminal (este ejecutable) de conexiones desde el panel del chat (opencode serve lanzado por el coordinador). `disconnect` elimina la entrada. Por su tamaño no amerita más detalle que este.

## Reglas no negociables (visibles en este proyecto)

- Paso 0: `GxBrainLaws.Nivel0.ContainsViolation(prompt)`, corre en `Chat.ProcessPrompt` y en `BuildEnvelopeFor` (terminal).
- CREATE nunca lleva diff; MODIFY/DELETE siempre abre `ShowDiffBlocking` y bloquea hasta que el usuario decide.
- `PhaseActionsMissingCreate` rechaza planes que tocan objetos inexistentes sin `create_object`/`restore_object` en el mismo plan.
- Un plan (identificado por hash de contenido) no se reaplica dos veces (`PlanAlreadyApplied`/`MarkPlanApplied`).
- Los agentes autónomos nunca aplican código activo, solo proponen comentado.
- `GXBRAIN_COMMON.md` prohíbe mencionar al usuario nombres internos de tools, DryRun, Sentinel o planId, y fija el formato obligatorio de `parm()` y comentarios de descripción.
- La tool nativa `question` está deshabilitada en los tres agentes de opencode (`phase-decompose`, `build`, `kb-agent`) por ser causa raíz documentada de cuelgues de ~520 segundos.

## Conexión con cortex y sentinel

- **cortex**: `GxBrain.Cortex.Context.ContextService` se instancia en `EnsureContextBuildStarted` y se invoca desde `ProcessPrompt`, `BuildEnvelopeFor` (terminal) y `RunAgentCore` (agentes) vía `BuildPromptContext`, además de `Refresh` y `GetKnownObjectNames`.
- **sentinel**: `GxBrain.Sentinel.SentinelSvc` se instancia en `StartHttpServer` junto con `DryRunEngine`, `KnowledgeLoader` y `KbMemoryAccessor`, y se invoca en el camino de escritura antes de tocar la KB real.
