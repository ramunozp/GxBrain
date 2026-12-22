# Componente cortex

## Responsabilidad

`cortex` arma el contexto textual que se envía al LLM en cada prompt del chat de GxBrain. Es
lógica pura de composición: lee metadatos y contenido real de la KB a través de interfaces
(`IKbReader`, `IObjectContentReader`) cuya implementación concreta vive fuera de este componente
(en `nexus`), combina eso con documentación RAG/skills embebida en el plugin, con conocimiento
custom del usuario, con agentes autónomos declarados en Markdown, con errores aprendidos por
Sentinel y con el historial reciente de la conversación, y entrega un único objeto
(`ContextEnvelope`) con el markdown final y su desglose por sección.

También administra artefactos persistentes derivados de la KB (manifest, inventario, grafo de
relaciones, snapshot para diffs) y dos registros de observabilidad por máquina (estadísticas de
modelo LLM y errores aprendidos), y carga la configuración de agentes automáticos (`AgentLoader`).

### Qué NO hace

- No toca el SDK de GeneXus ni la KB directamente — depende de `IKbReader`/`IObjectContentReader`
  (implementados en `nexus\GxBrain.Nexus.Tools\Context\`).
- No decide QUÉ hacer con el prompt (eso es `nexus`/`GxBrainCoordinator` y el LLM).
- No valida ni corrige el código generado (eso es `sentinel`).
- No persiste en SQL Server (usa archivos JSON/Markdown locales, vía `ContextStore` y los stores
  por máquina en `%XDG_DATA_HOME%/gxbrain` o `~/.local/share/gxbrain`).
- `BudgetManager` no limita ni mide el tamaño del contexto armado (eso lo hacen `TokenEstimator` /
  `EnvelopeBuilder`): solo reporta gasto ya incurrido, leído del historial persistido en
  `GxBrain.Memory` a través de `IMemoryService`.

## Estructura

Dos proyectos: `GxBrain.Cortex` (producción) y `GxBrain.Cortex.Test` (runner de tests NUnitLite,
híbrido CLI/embebido en el IDE — mismo patrón que otros `*.Test` del repositorio). Todo el código
de producción vive en una única carpeta, `Context/`, con ~35 archivos. Se agrupan aquí por
sub-área en vez de repartirlos en más carpetas, siguiendo la organización real del código.

### Orquestador

| Archivo | Responsabilidad |
|---|---|
| `ContextService.cs` | Punto de entrada único. `Build`/`Refresh` generan y persisten los 4 artefactos de la KB (manifest, inventario, relaciones, snapshot). `BuildPromptContext` arma, por cada prompt, el `ContextEnvelope`: detecta el objeto mencionado, aplica poda por `RequestCategory`, arma la "ley" (`SystemPromptBuilder`) y junta todas las secciones vía `EnvelopeBuilder`. |

### Detección de objeto y poda por intención

| Archivo | Responsabilidad |
|---|---|
| `ObjectDetector.cs` | Detecta qué objeto de la KB se menciona en el prompt, comparando contra el inventario vivo (regex de palabra completa, prioriza el nombre más largo). Lógica pura. |
| (en `GxBrain.Core.Models`) `RequestCategory.cs` | Enum de intención clasificada del pedido (Comment/Query/ErrorDiagnosis/Modify/Create/Delete/RefactorMultiObject), usado por `ContextService.BuildPromptContext` para podar selectivamente `MentionedRag` y relaciones cuando no aportan valor (caso real documentado: un pedido de comentar 109 líneas generaba 86.7KB de contexto). |

### Conocimiento RAG/skills

| Archivo | Responsabilidad |
|---|---|
| `KnowledgeLoader.cs` | Carga el conocimiento embebido del plugin (`Plugins/knowledge/`): pares RAG+skill universales (variables, buenas prácticas) y por tipo de objeto (~31 tipos GeneXus mapeados, ej. Transaction, Procedure, WebPanel, SDT, BC, DataProvider...). Además carga `knowledge_catalog.json` (catálogo de documentos con keywords, usado para traer RAG por MENCIÓN en el prompt, no solo por tipo) y conocimiento custom del usuario desde `{gxBrainDir}/rag` y `{gxBrainDir}/skill` (archivos `<tipo>_<contexto>.md` que se SUMAN al conocimiento base, nunca lo reemplazan; si el prefijo no matchea un tipo conocido, el archivo se trata como universal). Expone `EnsureCustomKnowledgeScaffold` para crear esas carpetas + README al arrancar. |
| `RagSectionExtractor.cs` | Extrae secciones `##` de un texto RAG/skill y lista sus títulos. Lógica pura, usada para contexto por tipo y para el loop `needs_knowledge` (no documentado en `cortex` mismo — el consumidor vive en `nexus`). |
| `ReinjectionPolicy.cs` | Decide cuándo reinyectar la "ley compacta" del agente en charlas largas, acumulando tokens por turno hasta superar un umbral. |

### Agentes autónomos

| Archivo | Responsabilidad |
|---|---|
| `AgentLoader.cs` | Carga definiciones de agentes (`AgentDefinition`, en `GxBrain.Core.Models`) desde archivos Markdown con front-matter, en dos niveles que se SUMAN: `Plugins/knowledge/agents/` (todas las KB) y `{gxBrainDir}/agents/` (una KB puntual) — mismo criterio que `KnowledgeLoader` aplica a rag/skill. Front-matter parseado a mano (`name`, `trigger`: on_open/on_create/on_modify, `objectTypes`, `tools`: read/write); un trigger desconocido o falta de `name` descarta el agente sin romper el arranque. Expone `GetAgentsFor(trigger, objectType)` y `EnsureAgentsScaffold` (crea `{gxBrainDir}/agents/README.md`). Consumido por `GxBrainCoordinator.Agents.cs` en `nexus`. |
| (en `GxBrain.Core.Models`) `AgentDefinition.cs` | Modelo del agente: nombre, `AgentTrigger` (Unknown/OnOpen/OnCreate/OnModify), tipos de objeto aplicables (vacío = todos), permisos de lectura/escritura, instrucciones en texto libre y ruta de origen. |

### Metadatos de la KB (manifest / inventario / relaciones / snapshot)

| Archivo | Responsabilidad |
|---|---|
| `KbObjectInfo.cs` | Modelo de entrada "pura": nombre, tipo, módulo y referencias salientes de un objeto de la KB. Lo produce `IKbReader`. |
| `IKbReader.cs` | Contrato para leer todos los objetos de la KB. Implementación real en `nexus` (`KbReader`/`UiKbReader`), vía SDK Artech. |
| `ManifestBuilder.cs` | Construye `KbManifest`: conteo por tipo, por módulo y "hotspots" (objetos más referenciados, top N). Lógica pura. |
| `InventoryBuilder.cs` | Construye la lista plana `KbInventoryItem` (nombre+tipo+módulo), ordenada por nombre. Lógica pura. |
| `RelationGraph.cs` | Grafo de relaciones de primer nivel: hijos (referencias salientes) y padres (quién referencia al objeto), deduplicado. Expone `ChildrenOf`/`ParentsOf` y `ToData()` para persistir. Lógica pura. |
| `SnapshotBuilder.cs` | Arma `KbContextEntry` por objeto con una firma (`Signature`) derivada de tipo+módulo+referencias — permite detectar "modificado" en `ContextDiff`. |
| `ContextDiff.cs` | Compara snapshot viejo vs. nuevo y determina agregados/eliminados/modificados. Clave real: `KbContextEntry.Key` (módulo+nombre), porque GeneXus permite el mismo nombre simple en módulos distintos (bug real documentado: un `ToDictionary` por `Name` tiraba excepción de clave duplicada). |
| `ContextStore.cs` | I/O puro: persiste/lee `context-snapshot.json`, `kb-manifest.json`, `kb-inventory.json`, `kb-relations.json` en un directorio dado. |
| `KbManifest.cs`, `KbInventoryItem.cs`, `KbContextEntry.cs`, `RelationData.cs`, `KbRelationsSnapshot.cs`, `ContextBuildResult.cs`, `ContextDiffResult.cs` | Modelos de datos de las estructuras anteriores. `ContextBuildResult` agrupa snapshot+inventario+manifest+grafo tras un `Build()`. `ContextDiffResult` expone `HasChanges`. |

### Contenido del objeto en foco

| Archivo | Responsabilidad |
|---|---|
| `IObjectContentReader.cs` | Contrato para leer estructura+parts reales del objeto en foco y la estructura real de un SDT mencionado. Implementación real en `nexus` (`KbObjectContentReader`/`UiObjectContentReader`). |
| `FocusObjectContent.cs`, `FocusLevel.cs`, `FocusAttribute.cs`, `FocusIndex.cs`, `FocusPart.cs` | Modelos del contenido real leído: niveles (Transaction/BC) con sus atributos (con flags PK/FK y `ForeignKeyTarget`) e índices, y `parts` (Rules/Events/Variables/Source...) ya como texto. |
| `FocusContentFormatter.cs` | Formatea `FocusObjectContent` + referencias padre/hijo a markdown para la sección "Contenido del objeto". Lógica pura. |
| `IPatternInfoReader.cs`, `PatternInfo.cs`, `PatternContextFormatter.cs` | Fase 5 WW+/patrones: contrato (impl. nexus `KbPatternInfoReader`/`UiPatternInfoReader`), DTO y formateador (tope 8 KB) del bloque "Patrón del objeto" del objeto en foco: generado (patrón, instancia, padre, rol + advertencia) o padre con instancia (índice de generados). Solo el objeto detectado, nunca en lote; sin patrón o fallo del SDK: sin bloque. Logs `[Patterns][Contexto]`. |

### Ensamblado final del prompt

| Archivo | Responsabilidad |
|---|---|
| `SystemPromptBuilder.cs` | Arma la "ley compacta": reglas de formato de respuesta según modo (JSON para chat vs. texto natural para terminal), reglas de idioma de respuesta (es/en/pt) aplicadas también a comentarios/descripciones del código generado (nunca a nombres de objetos ni a literales de negocio), tono, y un recordatorio periódico cada 10 mensajes. Las reglas extendidas (flujo de escritura, `validate_plan`, leyes) viven en archivos `.md` que carga `opencode` directamente, no aquí. |
| `ContextAssemblyInput.cs` | Bolsa de todas las partes candidatas del contexto (system prompt, manifest, RAG/skill universal y de tipo, RAG de objetos de fase, RAG por mención, definiciones de SDT, errores aprendidos, contenido del objeto, historial). |
| `ContextAssembler.cs` | Concatena las partes no vacías de `ContextAssemblyInput` con sus encabezados `##`. Expone tres variantes: `Assemble` (todo, para el envelope completo), `AssembleStable` (subconjunto que casi no cambia entre turnos: ley + manifest + RAG/skill universal y de tipo — se envía como `StaticContext`, deduplicado por hash de contenido) y `AssembleFresh` (subconjunto que debe mandarse siempre fresco: RAG de fase/mención, SDT, errores aprendidos, contenido del objeto, historial — se envía como `DynamicContext`). Esta separación existe por un bug real verificado en log (2026-07-19): sin ella, la sesión de `opencode` acumulaba copias casi idénticas del bloque estable turno a turno (~95K chars de más). |
| `EnvelopeBuilder.cs` | Arma el `ContextEnvelope` final: markdown completo + `StableMarkdown` + `FreshMarkdown`, metadata por sección (bytes/presencia) y totales (bytes, tokens estimados). |
| `ContextEnvelope.cs`, `ContextSection.cs` | Modelo de salida. `Markdown`/`Sections`/`totalBytes`/`totalTokensEstim` se serializan (viajan por el REST interno de `get_context`); `StableMarkdown`/`FreshMarkdown` son `[JsonIgnore]` — solo los usa el proceso in-process que arma el envelope. |
| `SystemPromptOptions.cs` | Opciones de entrada para `SystemPromptBuilder` (tono, tools de lectura/escritura derivadas del `ToolRegistry`, modo JSON vs. texto, número de mensaje, idioma). |
| `TokenEstimator.cs` | Estimación gruesa de tokens (~4 caracteres por token) para presupuesto/observabilidad, no exacta. |

### Progreso y observabilidad

| Archivo | Responsabilidad |
|---|---|
| `IContextProgress.cs`, `ContextProgressEvent.cs` | Contrato y evento de progreso durante `Build`/`Refresh` (fase, detalle, si terminó) — lo implementa el Panel/Coordinator para mostrar el avance al usuario (welcome + primer mensaje). |
| `BudgetManager.cs` | Reporta uso acumulado de LLM (tokens, costo, ciclos de corrección) por sesión o por toda la KB, leído de `IMemoryService.GetUsageStats` (en `GxBrain.Memory`, vía `GxBrain.Core.Interfaces`). No mide contexto — mide gasto ya ocurrido. |
| `ModelStatsStore.cs` | Estadísticas de éxito/fallo por modelo LLM, persistidas por MÁQUINA (`model_stats.json` en `%XDG_DATA_HOME%/gxbrain` o `~/.local/share/gxbrain`). Detecta "drift": si la tasa de éxito de la ventana reciente (últimas 20 llamadas) cae más de 15 puntos porcentuales por debajo del histórico acumulado (con mínimo de 40 llamadas históricas), devuelve un mensaje de alerta que el caller loguea como `[DRIFT:WARN]`. Best-effort, nunca rompe una llamada real al LLM. |
| `LearnedErrorsStore.cs` | Errores/reglas reales de GeneXus que Sentinel tuvo que corregir, persistidos por MÁQUINA (`learned_errors.md`, mismo directorio que `ModelStatsStore`) — no por KB ni por versión de GeneXus, para que la lección esté disponible sin importar en qué KB/versión se esté trabajando. `RecordRule` (regla condensada, preferible) y `RecordError` (mensaje crudo, respaldo) deduplican por prefijo+primeros 60 caracteres y recortan el archivo por tamaño (tope 60.000 caracteres, entradas de hasta 400). `LoadForContext` alimenta la sección "Reglas aprendidas de errores reales" del envelope. |

## Infraestructura

- **Target**: `.NET Framework 4.8` (`net48`), `Nullable disable`, `LangVersion latest` — mismo
  target que el resto del plugin, importa `GxBrain.props` para versión/paths compartidos.
- **`GxBrain.Cortex.csproj`**: paquete NuGet único, `Newtonsoft.Json 13.0.3` (serialización de
  todos los artefactos JSON: manifest, inventario, relaciones, snapshot, envelope, stats).
  Referencias de proyecto: `GxBrain.Core` (interfaces/modelos compartidos, `AgentDefinition`,
  `RequestCategory`, `IMemoryService`) y `GxBrain.Logging` (`GxLogger.For<T>()`).
- Sin dependencia del SDK Artech ni del panel de UI — por diseño, para poder testear la lógica con
  fakes de `IKbReader`/`IObjectContentReader`/`IContextProgress` sin levantar GeneXus.
- **`GxBrain.Cortex.Test.csproj`**: `OutputType=Exe`, `PlatformTarget=x86` (mismo target que
  `genexus.exe`, para poder correr embebido dentro del IDE además de por CLI), `NUnit`/`NUnitLite`
  3.14.0. Runner híbrido: `Program.Main` ejecuta `AutoRun` de NUnitLite. No entra en el plugin ni
  en el DEPLOY.

## Cobertura de tests (evidencia de qué se considera crítico)

`GxBrain.Cortex.Test\Context\` cubre: `SnapshotBuilder`, `InventoryBuilder`, `ManifestBuilder`,
`ObjectDetector`, `ReinjectionPolicy`, `RagSectionExtractor`, `RelationGraph`, `EnvelopeBuilder`,
`ContextStore`, `ContextDiff`, `ContextAssembler`, `FocusContentFormatter`, `SystemPromptBuilder`,
`ContextService` (con fakes de `IKbReader`/`IObjectContentReader`/`IContextProgress`) y
`KnowledgeLoader`. Es decir: toda la lógica pura de construcción/formateo de contexto y el
orquestador principal están cubiertos; los stores por máquina (`ModelStatsStore`,
`LearnedErrorsStore`) y `AgentLoader`/`BudgetManager`/`TokenEstimator` no tienen archivo de test
propio en este árbol.

## Flujo de datos / integración con nexus y sentinel

```
GxBrainCoordinator (nexus)
   │  crea ContextService(reader, store, progress, contentReader, knowledgePath, customKnowledgePath)
   │  reader        = KbReader / UiKbReader        (nexus\GxBrain.Nexus.Tools\Context)
   │  contentReader = KbObjectContentReader / UiObjectContentReader (idem)
   │
   ├─ ContextService.Build()/Refresh()  → genera y persiste manifest/inventario/relaciones/snapshot
   │                                       (ContextStore, JSON en disco junto a la KB)
   │
   └─ ContextService.BuildPromptContext(prompt, tone, readTools, writeTools, ...)
         → detecta objeto (ObjectDetector) contra el inventario vivo
         → arma ley (SystemPromptBuilder) con las tools reales del ToolRegistry (nexus)
         → junta RAG/skill (KnowledgeLoader) + agentes aplicables (AgentLoader, vía
           GxBrainCoordinator.Agents.cs) + errores aprendidos (LearnedErrorsStore)
         → lee contenido real del objeto en foco (IObjectContentReader) si corresponde
         → devuelve ContextEnvelope { Markdown, StableMarkdown, FreshMarkdown, Sections, totales }

OpenCodeHttpClient (nexus\GxBrain.Nexus.Plugin\Mcp\Runner)
   → recibe el envelope; envía StableMarkdown como StaticContext (deduplicado por hash de
     contenido, inyectado una sola vez por combinación) y FreshMarkdown como DynamicContext
     (siempre, en cada turno) a la sesión de opencode.

McpHttpServer (nexus)
   → expone el envelope serializado (Markdown/Sections/totales) por el endpoint REST interno
     get_context, para diagnóstico/otros consumidores del proceso.

Sentinel
   → no consume cortex directamente en este árbol de código; la única integración visible es que
     ContextService inyecta las lecciones que Sentinel graba vía LearnedErrorsStore.RecordError/
     RecordRule (persistidas por máquina) en la sección "Reglas aprendidas de errores reales" del
     próximo prompt.
```

## Puntos de extensión y convenciones importantes

- **Patrón "dos niveles que se suman, nunca se reemplazan"**: se repite en tres lugares —
  `KnowledgeLoader` (RAG/skill embebido del plugin + custom de `{gxBrainDir}/rag|skill`),
  `AgentLoader` (`Plugins/knowledge/agents/` + `{gxBrainDir}/agents/`), y en espíritu también en
  `LearnedErrorsStore`/`ModelStatsStore` (persistencia por máquina, independiente de la KB activa).
  Es la convención central de extensibilidad del componente: cualquier ampliación futura debería
  seguir el mismo esquema (archivo base del plugin + archivo custom del usuario que se combinan).
- **Convención `<tipo>_<contexto>.md`**: usada tanto por el RAG/skill custom como
  (implícitamente, por nombre de archivo libre) por los agentes; si el prefijo no matchea un tipo
  de objeto GeneXus conocido, el contenido se trata como universal en vez de descartarse.
- **Scaffolding automático**: `KnowledgeLoader.EnsureCustomKnowledgeScaffold` y
  `AgentLoader.EnsureAgentsScaffold` crean las carpetas + README al arrancar el MCP (una vez por
  sesión de GeneXus), regenerando el README siempre (no es dato de usuario) sin tocar los archivos
  que el usuario ya haya creado.
- **Poda de contexto por `RequestCategory`**: mecanismo explícito en
  `ContextService.BuildPromptContext` para evitar contexto sobredimensionado en pedidos simples
  (comentar, consultar, diagnosticar error, modificar) sin perder profundidad en los que sí la
  necesitan (crear, borrar, refactor multi-objeto) — documentado con un caso real medido en KB de
  producción.
- **Separación estable/fresco**: no es solo una optimización de tamaño sino un fix de un bug de
  acumulación real en la sesión de `opencode`; cualquier cambio a `ContextAssembler` debe mantener
  la división correcta entre lo que puede deduplicarse por hash (`AssembleStable`) y lo que debe
  mandarse siempre (`AssembleFresh`).
- **Identidad de objeto por `Módulo.Nombre`, no por `Nombre` solo**: convención necesaria porque
  GeneXus permite nombres simples repetidos en módulos distintos; cualquier código nuevo que
  indexe objetos de la KB por nombre debe usar `KbContextEntry.Key` o el mismo criterio.
- **Todo lo persistido a disco es best-effort y logueado con `Log.Warn`, nunca excepción dura**:
  aplica a `KnowledgeLoader`, `AgentLoader`, `LearnedErrorsStore`, `ModelStatsStore` — ninguno debe
  poder tumbar una llamada real al LLM por un archivo roto o IO fallida.
