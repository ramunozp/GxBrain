# nexus

## Responsabilidad general

`nexus` es el componente de más alto nivel de GxBrain. Es el único que conoce simultáneamente al usuario (panel IE embebido o terminal), al LLM (opencode) y al SDK real de GeneXus. Los otros tres componentes son consumidos por `nexus`, nunca al revés:

- `shared` — Core/Logging/Memory, sin dependencias de GeneXus.
- `cortex` — arma el contexto (system prompt + RAG + estado de la KB) para cada turno.
- `sentinel` — valida en DryRun y auto-corrige antes de que algo se escriba en la KB.

`nexus` es el "centro" porque orquesta todo el ciclo: recibe el pedido, pide el contexto a `cortex`, se lo pasa al LLM, recibe de vuelta un plan de acciones, lo hace validar por `sentinel`, y solo entonces ejecuta las tools reales sobre el SDK Artech de GeneXus — con aprobación explícita del usuario en el medio.

## Sub-proyectos reales

Confirmados por exploración de `Y:\GxBrain\V3.1\Plugins\src\nexus\`:

- **`GxBrain.Nexus.Plugin`** — el coordinador central (`GxBrainCoordinator.*.cs`, partial class dividida en ~18 archivos por responsabilidad), el servidor MCP (`McpHttpServer`), el pipeline de ejecución de escrituras (`ExecutionEngine`, `DiffBuilder`, `RollbackManager`), el `PhaseOrchestrator` para planes multi-objeto, y los clientes/runners de opencode (`OpenCodeHttpClient`, `OpenCodeServeRunner`). Ver `nexus-plugin.md`.
- **`GxBrain.Nexus.Tools`** — ~105 archivos .cs, alrededor de 66 tools MCP registradas manualmente en `ToolRegistry`, organizadas en 17 carpetas por categoría (Crud, Parts, Navigation, SDT, Transaction, Xpz, Ide, History, Memory, RecycleBin, Design, Documentation, Exo, UiTools). Ver `nexus-tools.md`.
- **`GxBrain.Nexus.Panel`** — panel del chat sobre el control `WebBrowser` (motor IE): `IeChatHtmlBuilder` (arma el HTML/JS embebido), `GxBrainIeHostObject` (puente JS↔C#), `GxBrainIePanel` (host `IToolWindow`), `GxBrainDiffPanel` (panel de diff para aprobar/rechazar cambios). Ver `nexus-panel.md`.
- **`GxBrain.Nexus.Connect`** — ejecutable CLI standalone, pequeño (un solo `Program.cs`), que permite conectar/desconectar una sesión de terminal al MCP server de una KB agregando una entrada remota en `opencode.json` local con el header `X-GxBrain-Origin: terminal`. Ver sección dedicada en `nexus-plugin.md` (no amerita doc propio por su tamaño).
- **`GxBrain.Nexus.Tools.Test`** — runner de tests para el pipeline de tools y de escritura (`ToolRegistryMetadataTests`, `WritePipelineTests`, tests de Design, Memory). Detallado en `nexus-tools.md`.

## Flujo de datos de punta a punta

```
Usuario (panel IE embebido o terminal vía Nexus.Connect)
    │
    ▼
GxBrainIeHostObject.ProcessMessage / McpHttpServer (header X-GxBrain-Origin distingue el origen)
    │
    ▼
GxBrainCoordinator.Chat.ProcessPrompt  (o  .Plan.ProposePhasesForTerminal si es multi-objeto)
    │  Paso 0: GxBrainLaws.Nivel0.ContainsViolation(prompt) — corta acá si viola una ley
    ▼
cortex.ContextService.BuildPromptContext   (envelope: leyes + skills + RAG + KB map + historial)
    │
    ▼
LLM vía opencode  (OpenCodeHttpClient habla con el proceso opencode serve levantado por OpenCodeServeRunner)
    │  el LLM devuelve un plan de tool calls (MCP)
    ▼
McpHttpServer  → tools de lectura: directo a GxTools ; tools de escritura: ExecuteWriteAction
    │
    ▼
sentinel.DryRunEngine  (valida sintaxis/semántica antes de tocar la KB real)
    │  si corrige: reintenta con la corrección; si falla: no se aplica nada
    ▼
DiffBuilder.Build  (arma before/after por Part; CREATE no genera diff, MODIFY/DELETE sí)
    │
    ▼
GxBrainDiffPanel (bloquea con ManualResetEventSlim hasta que el usuario aprueba o rechaza)
    │  aprobado
    ▼
ExecutionEngine.Execute  (arma RollbackEntry por acción ANTES de ejecutar, reintenta 1 vez si falla)
    │
    ▼
KB real de GeneXus (SDK Artech)  — si falla definitivamente: RollbackManager.RollbackToCheckpoint
```

Para planes que afectan varios objetos, `PhaseOrchestrator` descompone el trabajo en fases (`DecomposeIntoPhases`), ejecuta cada fase en una sesión opencode aislada (`ExecuteNextPhase`) y usa el mismo `RollbackManager` compartido con `ExecutionEngine` para poder revertir todas las fases aplicadas si una fase posterior falla.

## Puertos y arranque

Ambos puertos se calculan con el mismo hash del path de la KB (`GxBrainCoordinator.OpenCode.cs`), en rangos distintos:

```csharp
private static int ComputePort(string path) {
    unchecked { int h = 23; foreach (char c in path ?? "") h = h * 31 + c; return 5100 + Math.Abs(h % 900); }
}
private static int ComputeServePort(string path) {
    unchecked { int h = 23; foreach (char c in path ?? "") h = h * 31 + c; return 4100 + Math.Abs(h % 900); }
}
```

- **MCP server** (`McpHttpServer`, `HttpListener`): rango 5100-5999. Escucha JSON-RPC (`initialize`, `tools/list`, `tools/call`, `notifications/*`) sobre `POST /`; `GET /` responde 405 (protocolo Streamable HTTP, sin SSE). También expone `POST /context/prompt` para pedir el envelope de `cortex` directo.
- **opencode serve**: rango 4100-4999. Proceso externo (`opencode.exe serve --port N`) arrancado y supervisado por `OpenCodeServeRunner` (Win32 Job Object para matar el árbol de procesos al cerrar GeneXus). `OpenCodeHttpClient` es quien le habla por HTTP para manejar sesiones, inyectar contexto y cancelar turnos.

El arranque completo ocurre en `GxBrainCoordinator.Lifecycle.Start()`: `EnsureSettings → BuildToolLists → StartHttpServer → InitAgentEngine → EnsureContextBuildStarted → WirePendingIePanel`.

## Reglas no negociables encontradas en el código

- **Paso 0 obligatorio**: `GxBrainLaws.Nivel0.ContainsViolation(prompt)` corre tanto en el chat (`ProcessPrompt`) como en terminal (`BuildEnvelopeFor`) antes de armar cualquier contexto.
- **CREATE sin diff, MODIFY/DELETE con diff**: un `create_object` (o similar) se ejecuta directo tras la aprobación de la tarjeta de plan; cualquier modificación o borrado agrupa las acciones por objeto y abre `GxBrainDiffPanel`, bloqueando hasta que el usuario apruebe o rechace explícitamente.
- **Nunca aplicar sobre objetos inexistentes sin crearlos**: `PhaseActionsMissingCreate` rechaza cualquier plan que toque un objeto que no existe en la KB sin incluir `create_object`/`restore_object` en el mismo plan.
- **Un plan no se reaplica dos veces**: `PlanAlreadyApplied`/`MarkPlanApplied` identifica planes por hash de contenido.
- **Agentes autónomos nunca aplican código activo**: los triggers `OnOpen/OnModify/OnCreate` de `GxBrainCoordinator.Agents.cs` solo insertan sugerencias comentadas (`ConvertAgentActionsToCommentedSuggestions`, tag `GxBrain Agente:`), nunca modifican código real.
- **Prohibido exponer detalles internos al usuario final**: `GXBRAIN_COMMON.md` (generado por `WriteAgentInstructions`) instruye al LLM a nunca mencionar nombres técnicos de tools, DryRun, Sentinel o planId en las respuestas al usuario.
- **Rollback compartido entre `ExecutionEngine` y `PhaseOrchestrator`**: ambos usan la misma instancia de `RollbackManager` — tener instancias separadas fue un bug catastrófico documentado en el propio código ("se revirtieron N fases" sin revertir nada realmente).
- **Tool nativa `question` deshabilitada** en los tres agentes de opencode (`phase-decompose`, `build`, `kb-agent`) por ser causa raíz de cuelgues de ~520 segundos, documentado en el código.

## Conexión con cortex y sentinel

- **cortex**: `GxBrain.Cortex.Context.ContextService`, instanciado en `EnsureContextBuildStarted` y usado desde `ProcessPrompt`, `BuildEnvelopeFor` (terminal) y `RunAgentCore` (agentes autónomos) vía `BuildPromptContext`.
- **sentinel**: `GxBrain.Sentinel.SentinelSvc`, instanciado en `StartHttpServer` junto con `DryRunEngine`, `KnowledgeLoader` y `KbMemoryAccessor`. Se invoca en el camino de escritura antes de que `ExecutionEngine` toque la KB real.
