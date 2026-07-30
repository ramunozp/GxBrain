# nexus-panel (GxBrain.Nexus.Panel)

Contiene el panel de chat embebido en el IDE de GeneXus, implementado sobre el control `WebBrowser` (motor IE) — el HTML/CSS/JS se genera como un único documento en memoria y se inyecta con `DocumentText`.

## Archivos principales

- **`IeChatHtmlBuilder.cs`**: clase estática con el método `Build(modelsJson, version)`, que arma con `StringBuilder` todo el HTML+CSS+JS del panel de chat en un único documento. Incluye: toolbar (selector de modelo, nivel de razonamiento, sesión, configuración), panel de estadísticas (tokens de entrada/salida, costo), pantalla de bienvenida con logo ASCII, modal de settings, modal de disclaimer de solo lectura, y área de progreso de construcción de contexto de la KB. El JS embebido define el puente: `gxOnHostMessage(json)` (dirección C#→JS) y `jsPost`/`jsCall` (dirección JS→C#, vía `window.external.ProcessMessage`).

- **`GxBrainIeHostObject.cs`**: clase `[ComVisible(true)]`, expuesta como `ObjectForScripting` del `WebBrowser`. Su método `ProcessMessage(string json)` parsea el JSON recibido (siempre con un campo `type`) y lo reenvía a través del delegate `OnProcessMessage` hacia el coordinador; los tipos desconocidos solo generan un log de warning, sin excepción. Tipos de mensaje JS→C# confirmados: `htmlReady`, `init`, `log`, `sendPrompt`, `setModel`, `setReasoningEffort`, `stopPrompt`, `confirmPlan`, `confirmPhasePlan`, `confirmDocsSections`, `cancelPlan`, `saveApiKey`, `saveSettings`, `checkAuth`, `newSession`, `getModel`, `getServeAuth`, `openExternalUrl`.

- **`GxBrainIePanel.cs`**: implementa `IToolWindow` — es el panel real que hostea el `WebBrowser` (usando una subclase `IeBrowserEx` con manejo propio de Ctrl+V/C/X). Inicializa `DocumentText` con el HTML producido por `IeChatHtmlBuilder.Build`, engancha `HostObject.OnProcessMessage`. Sincroniza el estado "listo" combinando `_gotHtmlReady` y `_docCompleted` (ambos deben cumplirse antes de `TryFireReady`), encola mensajes pendientes en `_pendingMessages` mientras el panel no está listo, y expone `SendToJs(data)`, que invoca `gxOnHostMessage` vía `InvokeScript` — con un fallback `UpdateDomDirect` que actualiza el DOM directamente (bypaseando el script) para casos como `contextProgress`/`resetChat`. Detecta la posición del dock (Left/Right/Top/Bottom) por reflexión sobre `UltraWinDock`.

- **`GxBrainDiffPanel.cs`**: otro `IToolWindow`, el panel de diff, construido sobre `DiffPlex.WindowsForms.Controls.DiffViewer`. Muestra uno o varios diffs (uno por Part modificada) apilados verticalmente con scroll, con botones Copiar/Aprobar/Rechazar que disparan los delegates `OnApproved`/`OnRejected`. Traduce nombres técnicos de Part al español para el usuario (`FriendlyPartName`: `SourcePart`→"Código", `RulesPart`→"Reglas y parámetros", etc.). Es el panel que bloquea `ShowDiffBlocking` en `GxBrain.Nexus.Plugin`.

- **`GxBrainPanel.cs`**: helper estático sin lógica de negocio, solo genera el ícono/bitmap del panel (dos círculos + un rectángulo dibujados a mano).

- **`GxBrainHostObject.cs` + `OpenCodeHelper.cs`**: `GxBrainHostObject.GetAvailableModelsStatic(workDir)` ejecuta `opencode models` (vía `OpenCodeHelper.ExecuteCommand`, que crea el proceso con `Process.Start` y timeout) y parsea la salida a JSON (`[{id, name}]`) para poblar el combo de modelos del panel.

## Inicialización del control WebBrowser (IE)

`GxBrainIePanel` inyecta el HTML directamente en `DocumentText` del `WebBrowser`, el motor IE embebido de WinForms — la lógica de `HandleCreated` se limita a preparar el host object y encolar el arranque del documento.

## Patrón de mensajes tipado (JS ↔ C#)

Todo mensaje es JSON con un campo `type`.

- **JS → C#**: siempre vía `window.external.ProcessMessage(JSON.stringify({type, params}))`. Existe una variante `jsCall` que agrega un `id` y espera una respuesta correlacionada por ese `id` (mapa `_pmap` del lado JS).
- **C# → JS**: `gxOnHostMessage(json)`, con un switch sobre `json.type`. Tipos confirmados: `response`, `initModels`, `initSettings`, `initHistory`, `contextProgress`, `firstMessage`, `setModel`, `confirmResult`, `thinking`, `updateStats`, `keyStatus`, `actionSummary`, `phaseThinking`, `sentinelProgress`, `phaseMessage`, `serveAuth`, `resetChat`, `agentStatus`, `notice`.

## GxBrain.Nexus.Connect

Proyecto pequeño y autocontenido: un único `Program.cs`, ejecutable CLI standalone (no corre dentro del IDE de GeneXus ni del proceso del plugin). Se ejecuta desde la carpeta `web/GxBrain` de una KB con los comandos `connect` (default), `disconnect` o `--help`. Lee el puerto MCP desde `mcp_port.txt` (`ResolvePort`) y agrega/quita en el `opencode.json` local una entrada MCP remota:

```json
"gxbrain": { "type": "remote", "url": "http://localhost:{port}", "headers": { "X-GxBrain-Origin": "terminal" } }
```

El header `X-GxBrain-Origin: terminal` es el mecanismo real que permite a `McpHttpServer` (en `GxBrain.Nexus.Plugin`) distinguir una conexión desde terminal (este ejecutable) de una conexión desde el panel del chat (opencode serve, lanzado por el coordinador, que usa `X-GxBrain-Origin: chat`). Por su tamaño no justifica un documento propio más extenso.
