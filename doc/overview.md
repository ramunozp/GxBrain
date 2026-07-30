# GxBrain — Visión general de la arquitectura

Plugin DLL para GeneXus 18 (MEF/AbstractPackageUI, .NET Framework 4.8, x86). Expone un chat con
LLM (vía `opencode`) capaz de leer y modificar objetos de una Knowledge Base de GeneXus, con un
pipeline de validación (DryRun contra el SDK real + auto-corrección con Sentinel) antes de que
cualquier cambio llegue a la KB real, y aprobación explícita del usuario en todo momento.

Este documento es el punto de entrada. El detalle de cada componente vive en su propio archivo:

- [`cortex.md`](cortex.md) — arma el contexto que se le manda al LLM en cada prompt.
- [`nexus.md`](nexus.md) — el orquestador central (coordinador, tools MCP, panel, terminal).
  Desglose interno: [`nexus-plugin.md`](nexus-plugin.md), [`nexus-tools.md`](nexus-tools.md),
  [`nexus-panel.md`](nexus-panel.md).
- [`sentinel.md`](sentinel.md) — valida (DryRun) y auto-corrige el código antes de aplicarlo.
- [`shared.md`](shared.md) — interfaces, modelos, logging y persistencia SQL Server, base sin
  dependencias externas. Desglose interno: [`shared-core.md`](shared-core.md),
  [`shared-memory.md`](shared-memory.md).

## Los 4 componentes y la dirección de las dependencias

```
shared   ←──────────────┐
  ↑                      │
  │  (todos dependen      │  (nadie depende de vuelta)
  │   de shared)          │
  │                      │
cortex   ──────────────→ │
  ↑                      │
  │                      │
sentinel ──────────────→ │
  ↑                      │
  │                      │
nexus    ────────────────┘   (nexus depende de cortex Y de sentinel; es el único
                               que los conoce a los dos al mismo tiempo)
```

- **`shared`** (`Plugins/src/shared/`) — `GxBrain.Core`, `GxBrain.Logging`, `GxBrain.Memory`. Sin
  dependencias externas de GeneXus, sin referencias a ningún otro componente del plugin. Es la
  base: interfaces, modelos (DTOs), logging por clase (`GxLogger.For<T>()`), y persistencia SQL
  Server (historial de prompts, settings, caché, papelera de reciclaje).
- **`cortex`** (`Plugins/src/cortex/`) — `GxBrain.Cortex`. Lógica pura de composición de contexto:
  detecta el objeto mencionado en el prompt, junta RAG/skills (base del plugin + custom por KB,
  siempre sumando nunca reemplazando), agentes autónomos declarados en Markdown, errores
  aprendidos de Sentinel, e historial reciente — todo en un único `ContextEnvelope`. No toca el
  SDK de GeneXus directamente (depende de interfaces implementadas en `nexus`).
- **`sentinel`** (`Plugins/src/sentinel/`) — `GxBrain.Sentinel.Refiner`. Valida un plan de
  cambios contra el SDK real de GeneXus usando objetos temporales desechables (`GxBTmp_`), y si
  falla, pide al LLM que corrija el código con el error real de GeneXus como guía (hasta 5
  ciclos). No decide si el usuario aprueba, ni aplica el plan final — eso es de `nexus`.
- **`nexus`** (`Plugins/src/nexus/`) — `GxBrain.Nexus.Plugin`, `GxBrain.Nexus.Tools`,
  `GxBrain.Nexus.Panel`, `GxBrain.Nexus.Connect`. El orquestador central: conoce al usuario (panel
  IE embebido o terminal), al LLM (opencode) y al SDK real de GeneXus (~66 tools MCP). Pide contexto
  a `cortex`, manda el plan del LLM a validar por `sentinel`, y solo entonces ejecuta las tools
  reales — con aprobación explícita bloqueante para toda modificación o borrado.

## Flujo de datos de punta a punta

```
Usuario (panel IE embebido o terminal vía Nexus.Connect)
    │
    ▼
GxBrainCoordinator (nexus) — Paso 0: GxBrainLaws.Nivel0, corta acá si viola una ley
    │
    ▼
cortex.ContextService.BuildPromptContext → ContextEnvelope (leyes + RAG + KB map + historial)
    │
    ▼
LLM vía opencode (OpenCodeHttpClient / OpenCodeServeRunner)
    │  devuelve un plan de tool calls (MCP)
    ▼
McpHttpServer (nexus) → lecturas directo a GxTools; escrituras a ExecuteWriteAction
    │
    ▼
sentinel.DryRunEngine (+ SentinelSvc si falla y hay que corregir con el LLM)
    │
    ▼
DiffBuilder (nexus) — CREATE no genera diff; MODIFY/DELETE sí
    │
    ▼
GxBrainDiffPanel — bloquea hasta aprobación explícita del usuario
    │
    ▼
ExecutionEngine.Execute (nexus) → KB real de GeneXus (rollback si falla)
```

Para planes que afectan varios objetos, `PhaseOrchestrator` (en `nexus`) descompone el trabajo en
fases y ejecuta cada una en una sesión de opencode aislada, compartiendo el mismo
`RollbackManager` que `ExecutionEngine` para poder revertir todas las fases si una posterior
falla.

## Reglas no negociables que atraviesan todo el proyecto

Confirmadas leyendo el código real (no son solo convención de documentación):

1. **Aprobación explícita siempre** — ningún cambio se aplica sin que el usuario lo apruebe. CREATE
   se ejecuta directo tras aprobar la tarjeta del plan (no hay "antes" que diferenciar); MODIFY/
   DELETE además abren una ventana de diff bloqueante.
2. **Los agentes autónomos de KB proponen, nunca aplican código activo** — todo código que un
   agente (`on_open`/`on_create`/`on_modify`) proponga se inserta comentado y atribuido, el código
   real nunca se toca sin que el usuario decida aplicarlo a mano.
3. **Sin estado global/estático** — `SessionContext` viaja siempre como parámetro.
4. **Sin catch sin log** — todo `catch` llama `Log.Error()`/`Log.Warn()`.
5. **Nunca instalar GeneXus automáticamente** — no `genexus.exe /Install`, no copiar DLLs a
   `C:\GeneXus\...\Packages\` por decisión propia; la instalación siempre es manual.
6. **Patrón "dos niveles que se suman, nunca se reemplazan"** — se repite en RAG/skill
   (`Plugins/knowledge/` + `{gxBrainDir}/rag|skill`) y en agentes autónomos
   (`Plugins/knowledge/agents/` + `{gxBrainDir}/agents/`): la convención central de extensibilidad
   del proyecto.
7. **Todo lo persistido a disco (RAG custom, agentes, lecciones aprendidas, stats de modelo) es
   best-effort** — un archivo roto o una IO fallida nunca debe tumbar una llamada real al LLM.

## Dónde seguir leyendo

Para tocar código en un componente puntual, empezar por su documento — cada uno lista estructura,
infraestructura (dependencias reales de los `.csproj`), el flujo interno paso a paso, y las
convenciones/reglas duras encontradas en el código, no supuestas.
