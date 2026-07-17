# ContextSvc (cortex) — Integración con GeneXus (parte B)

> El núcleo de `cortex` (`GxBrain.Cortex`) está **implementado y testeado** (15 tests verdes, lógica pura).
> Falta el **cableado con GeneXus**, que toca SDK/KB viva y UI — eso se verifica en el IDE. Acá está el
> código listo para pegar + dónde va. Marcado con ⚠️ lo que hay que confirmar contra el SDK real.

## Mapa de lo que falta cablear

| # | Pieza | Módulo | Verificación |
|---|---|---|---|
| 1 | `KbReader` (impl de `IKbReader`) | nexus (`GxBrain.Nexus.Tools`) | compila + run en GeneXus |
| 2 | `PanelContextProgress` (impl de `IContextProgress`) | nexus (Panel) | run en GeneXus |
| 3 | Cableado en `GxBrainCoordinator` (build al abrir + timer 1h + gating + 1er mensaje) | nexus (Plugin) | run en GeneXus |
| 4 | Welcome UI (news + botón "iniciar {chat}" + ocultar barra) | nexus (Panel) | run en GeneXus |
| 5 | Hooks incrementales (crear/modificar/eliminar) | nexus (ExecutionEngine/GxTools) | run en GeneXus |

**Referencias de proyecto a agregar:** `GxBrain.Nexus.Tools` y `GxBrain.Nexus.Plugin` → `ProjectReference` a `..\..\cortex\GxBrain.Cortex\GxBrain.Cortex.csproj`.

---

## 1. `KbReader` — implementación de `IKbReader` (nexus)

Produce los `KbObjectInfo` (nombre, tipo, módulo, referencias) leyendo la KB. Reusar las tools de lectura
que ya existen en `GxBrain.Nexus.Tools` (no SDK crudo). ⚠️ Confirmar los nombres exactos de las tools y
sus salidas contra el `ToolRegistry`.

```csharp
// Plugins/src/nexus/GxBrain.Nexus.Tools/Context/KbReader.cs
using System.Collections.Generic;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>Lee la KB real vía GxTools y arma los KbObjectInfo que consume cortex.</summary>
    public sealed class KbReader : IKbReader
    {
        private readonly SessionContext _session;
        public KbReader(SessionContext session) { _session = session; }

        public IReadOnlyList<KbObjectInfo> ReadAll()
        {
            var result = new List<KbObjectInfo>();
            // ⚠️ Usar el inventario vivo (p.ej. ListObjectsByTypeTool / SearchKbObjectsTool)
            //    + referencias (ExportRefsXpzTool usa obj.GetReferences()).
            // Por cada objeto de la KB:
            //   var refs = obj.GetReferences().Select(r => model.Objects.Get(r.To)?.Name)...
            //   result.Add(new KbObjectInfo(obj.Name, obj.Type, obj.Module, refs));
            return result;
        }
    }
}
```

> El patrón de referencias (`GetReferences()` / `GetReferencesTo()`, ns `Artech.Udm.Framework.References`)
> ya está verificado en `ExportRefsXpzTool.cs` — reusar ese mismo acceso.

---

## 2. `PanelContextProgress` — impl de `IContextProgress` (nexus/Panel)

Recibe los eventos de progreso de cortex y los manda al panel (sección de news del welcome).

```csharp
// Plugins/src/nexus/GxBrain.Nexus.Panel/Context/PanelContextProgress.cs
using System;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Panel.Context
{
    /// <summary>Relata el progreso de la generación del contexto a la UI (welcome news).</summary>
    public sealed class PanelContextProgress : IContextProgress
    {
        private readonly Action<string, bool> _toUi; // (detalle, done) -> postear al panel
        public PanelContextProgress(Action<string, bool> toUi) { _toUi = toUi; }

        public void Report(ContextProgressEvent ev) => _toUi?.Invoke(ev.Detail, ev.Done);
    }
}
```

El `Action<string,bool>` lo provee el Panel: postea un JSON al panel, p.ej.
`{ "type":"context-progress", "detail":"Armando inventario", "done":false }`.

---

## 3. Cableado en `GxBrainCoordinator` (nexus/Plugin)

Reemplaza el stub. Pseudocódigo del orden:

```csharp
// al construir el coordinator / abrir el panel:
var envDir   = /* {environment activo}/web/GxBrain */;
var store    = new ContextStore(System.IO.Path.Combine(envDir, "context"));
var reader   = new KbReader(_session);
var progress = new PanelContextProgress((detail, done) => ChatPanel.PostContextProgress(detail, done));
var ctxSvc   = new ContextService(reader, store, progress);

// 1) BUILD al abrir (primera vez en la sesión), en background:
System.Threading.Tasks.Task.Run(() =>
{
    var result = ctxSvc.Build();                       // emite progreso -> welcome news
    _contextReady = true;                              // habilita el envío
    ChatPanel.PostFirstMessage(ResumeContexto(result)); // 1er mensaje con el detalle
});

// 2) REFRESH cada KnowledgeTtlHours (setting EXISTENTE, default 1h):
var hours = _settings.KnowledgeTtlHours > 0 ? _settings.KnowledgeTtlHours : 1;
_ctxTimer = new System.Threading.Timer(_ =>
{
    var diff = ctxSvc.Refresh();
    if (diff.HasChanges) ChatPanel.PostContextProgress(
        $"Contexto actualizado: +{diff.Added.Count} / -{diff.Removed.Count} / ~{diff.Modified.Count}", true);
}, null, (long)hours*3600*1000, (long)hours*3600*1000);

// 3) GATING: en ProcessPrompt, si !_contextReady -> devolver "esperá, cargando contexto".
```

- **Setting:** reusar el **existente** `GxBrainSettings.KnowledgeTtlHours` (default 1) — NO crear uno nuevo.
- **Resumen del 1er mensaje** (`ResumeContexto`): usar `result.Inventory.Count`, `result.Manifest.CountByType`, hotspots. Si aún no terminó → "ejecutándose".

---

## 4. Welcome UI (nexus/Panel)

En el HTML del chat, debajo del welcome de opencode:

- **Sección de news/avisos** (`<div id="context-news">`) que escucha los mensajes `context-progress`
  y muestra "Generando contexto… {detalle}" / "Contexto generado".
- **Botón "iniciar {chat}"** — el texto sale del **tono** (ej. formal: "Iniciar conversación";
  informal: "¡Arrancá el chat!"). Al click: ocultar welcome, mostrar el chat.
- **Barra de entrada oculta** mientras está el welcome (`display:none`), y **deshabilitada** hasta
  que llegue `context-progress` con `done:true` (gating del punto 3).
- Al pasar al chat, el **primer mensaje** es el resumen (lo postea `PostFirstMessage`).

---

## 5. Hooks incrementales (independiente del refresh 1h)

Tras crear/modificar/eliminar un objeto (en `ExecutionEngine` / las tools de escritura), notificar a cortex:

- **Crear:** agregar el objeto al snapshot + recomputar sus relaciones.
- **Modificar:** recalcular su firma; los **afectados** = `RelationGraph.ParentsOf(nombre)` (quién lo referencia).
- **Eliminar:** quitar del snapshot; afectados = quién lo referenciaba.

> La lógica de "afectados" ya está disponible y testeada: `RelationGraph.ParentsOf(...)`.
> El recálculo puntual reusa `SnapshotBuilder.Signature(obj)` + `ContextDiff` si se quiere reportar el cambio.
> Persistir con `ContextStore.SaveSnapshot(...)`.

---

## Pendiente posible (NO ahora)

- **Guardar el contexto en BD (Memory) en vez de archivos JSON.** Hoy `ContextStore` usa archivos
  (lo lee opencode). A futuro, para KBs grandes, se puede agregar una impl SQL reusando `GxBrain.Memory`
  (ya existe), sin tocar `ContextService` (basta abstraer `ContextStore` en una interfaz). **No se hace
  ahora** — a `GxBrain.Memory` no se le toca nada por el momento, solo se reusará cuando convenga.

## Cierre fino de cortex — PENDIENTE (revisar después)

Lo que `BuildPromptContext` arma hoy: ley (tools+tono) + resumen manifest + objeto en foco (1er nivel).
Falta sumar / ajustar (a futuro, no ahora):

- **RAG/skill**: cargar los archivos de `knowledge/` y agregar las secciones por tipo de objeto (`RagSectionExtractor` ya existe; falta el cargador de archivos + catálogo).
- **Historial**: incluir los últimos N mensajes en el contexto del prompt.
- **Tono**: leerlo de settings (`GxBrainSettings.Tone` vía `SettingsRepository`) y pasarlo — hoy va vacío.
- **Refresh por tiempo**: leer `KnowledgeTtlHours` real (hoy hardcodeado a 1h en el Coordinator).
- **Filtrar** Categories/Folders del contexto.
- **Diff al abrir** en vez de pisar.
- Modelo **híbrido**: RAG+skill del tipo detectado upfront + loop `needs_knowledge`.

## Resumen

- **cortex (A):** hecho y verde — `ContextService.Build/Refresh`, manifest/inventario/relaciones, diff,
  detección de objeto, system prompt, reinyección, persistencia. Corre por CLI/IDE (NUnitLite).
- **nexus (B):** este doc — `KbReader`, `PanelContextProgress`, cableado del Coordinator (build/timer/gating/
  1er mensaje), welcome UI y hooks incrementales. Se implementa y verifica dentro de GeneXus.
