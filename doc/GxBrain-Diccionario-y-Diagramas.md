# GxBrain — Diccionario de Términos y Diagramas por Niveles

> Documento de referencia de arquitectura de GxBrain V3.1, verificado contra el código (versión `0.0.1.1468`, SDK Artech `18.14.5`).
>
> **Aviso de estado:** los diagramas describen la **arquitectura real implementada** en V3.1. Todos los módulos y componentes descritos están implementados. Cada componente lleva una etiqueta de estado: **[OK]** existe y funcional, **[OK/vía]** existe con nombre distinto.
>
> **Arquitectura dual (implementada):** GxBrain funciona desde **dos interfaces** — el chat del panel (WebBrowser IE en GeneXus) y la terminal de opencode. En ambas, **opencode es el host/client MCP** (tiene el LLM y es dueño del loop LLM↔tools). El **server MCP de GxBrain** (puerto 5100+hash) **NO es el hub central**: es **llamado por** opencode (`tools/call`) y devuelve resultados. El Coordinator ensambla el lado server y, en el Chat, lanza `opencode serve` y le habla por `OpenCodeHttpClient`; en la terminal el host es el opencode propio del usuario. **Estado V3.1:** el server MCP (`McpHttpServer.cs`, 497 líneas) y todo el pipeline (ContextService, SentinelSvc, DryRunEngine, ExecutionEngine, RollbackManager, DiffBuilder) **ya están implementados y funcionales**.
>
> **Cómo leer los diagramas:** están en **Mermaid** (se ven como diagramas reales en GitHub y VS Code). Cada nivel es **el sistema completo**, dibujado con más detalle que el anterior (como un zoom). El **color** indica a qué **módulo** (carpeta de proyecto) pertenece cada componente.

---

## 1. Diccionario de Términos

### 1.0 Módulos del proyecto (qué son y su función)

| Módulo | Carpeta | Qué es | Función principal | Estado |
|---|---|---|---|---|
| 🟩 **nexus** | `GxBrain.Nexus.*` | La capa visible y el director | UI del chat (**Panel** + persistencia), orquestación del flujo y la sesión (**Coordinator**), las 71 tools fijas (+6 condicionales) que tocan la KB (**GxTools**), el server MCP (**McpHttpServer**), el **DiffBuilder**, el **ExecutionEngine**, el **RollbackManager** y la orquestación multi-fase (**PhaseOrchestrator**) | **[OK]** (todo funcional) |
| 🟦 **shared** | `GxBrain.Core / Logging / Memory` | La base común | Modelos de datos, logging, memoria SQL (**MemoryRepository**), guardrail de entrada (**GxBrainLaws**), settings (**SettingsRepository**), caché, papelera de reciclaje | **[OK]** (todo funcional) |
| 🟨 **cortex** | `cortex/` | El que prepara el contexto | Arma lo que el LLM necesita: manifest/inventario, RAG + skill, contenido del objeto, la **"ley" inyectable**, el tono, snapshots/diff de la KB y errores aprendidos (**ContextService** + ~20 sub-componentes) | **[OK]** (funcional; ~40 .cs files) |
| 🟧 **sentinel** | `sentinel/` | El corrector y validador | Si DryRun falla, corrige el código generado usando el error real de GeneXus, máx 5 ciclos (**SentinelSvc**), con acceso acotado (**KbMemoryAccessor**) al objeto en foco + relaciones de 1er nivel en cada ciclo. También contiene el **DryRunEngine** (validación barata + fuerte, ahora simula también edición de objetos existentes, no solo creación) | **[OK]** (SentinelSvc 385 líneas + DryRunEngine 960 líneas) |
| 🟪 **mcp** | `nexus/Plugin/Mcp/` (subcarpeta) | El server de tools que opencode llama | **server MCP** (puerto 5100+hash) — es el **server** que **opencode (host) llama** por `tools/call`; **NO** es un hub ni la entrada. Incluye **McpHttpServer**, **GxToolsWrapper**, **OpenCodeServeRunner** y **OpenCodeHttpClient** (estos dos solo Chat), **ExecutionEngine** y **RollbackManager** | **[OK]** (10 .cs files, todo funcional) |
| ⬜ externo | — | Fuera del plugin | **opencode serve** (LLM), **KB GeneXus** (vía SDK), **SQL Server** | — |

### 1.1 Plataforma y entorno

| Término | Tipo | Descripción |
|---|---|---|
| **GxBrain** | Producto | Plugin DLL para GeneXus 18 que conecta el IDE con un LLM para crear/modificar objetos de la KB. |
| **GeneXus 18** | Plataforma | IDE de desarrollo low-code donde corre el plugin (.NET 4.8, x86). |
| **KB (Knowledge Base)** | Concepto | Repositorio de todos los objetos GeneXus (Transactions, Procedures, SDTs, etc.). |
| **SDK Artech** | Librería | API de GeneXus (`Artech.*`) build 18.15.13 para leer/escribir objetos de la KB. |
| **WebBrowser (IE/Trident)** | Tecnología | Navegador embebido (Internet Explorer) usado para la UI del chat. x86. |
| **opencode / opencode serve** | Dependencia externa | CLI que actúa de middleware con el LLM. `serve` levanta un servidor HTTP local. |
| **LLM** | Concepto | Modelo de lenguaje grande que genera el código/acciones. |
| **net48 / x86** | Build | .NET Framework 4.8, plataforma 32 bits (obligatoria por `genexus.exe`). |

### 1.2 Componentes del pipeline

| Término | Módulo | Descripción |
|---|---|---|
| **GxBrainIePanel** | nexus | UI del chat con WebBrowser (IE/Trident). Manda/recibe mensajes JSON vía COM. Detecta dock vía Infragistics. **[OK]** |
| **GxBrainCoordinator** | nexus | Orquesta todo el flujo y la sesión. Punto de entrada desde el panel. Incluye persistencia de estado del panel (dock, tamaño, visibilidad). Levanta el server MCP. Lanza `opencode serve` para el Chat. **[OK]** (957+ líneas) |
| **ContextService** | cortex | Fachada pública: `Build()`/`Refresh()` arman/persisten manifest+inventory+relations+snapshot (vía `ContextStore`); `BuildPromptContext()` arma el `ContextEnvelope` por prompt delegando el ensamblado final a `ContextAssembler`+`EnvelopeBuilder`. **[OK]** (231 líneas) |
| **OpenCodeHttpClient** | nexus/Mcp | **Cliente** hacia opencode serve (no un LLM propio). El LLM y el loop viven en opencode. Parsea la respuesta. Solo Chat. Implementa `ILlmRunner`. **[OK]** |
| **DryRunEngine** | sentinel | Prueba que las acciones corran contra la KB real, sin LLM. Nivel barato (memoria) y fuerte (temp físico, ahora seedeando el estado real existente del objeto antes de validar). **[OK]** (960 líneas) |
| **SentinelSvc** | sentinel | Corrige el código generado **solo si DryRun falla**, usando un LLM. Máx 5 ciclos. Rule-sets por tipo como data. **[OK]** (385 líneas) |
| **ExecutionEngine** | nexus/Mcp | Ejecuta las acciones de escritura en modo transaccional, con 1 reintento. **[OK]** (300 líneas) |
| **RollbackManager** | nexus/Mcp | Deshace acciones aplicadas en orden inverso si algo falla. **[OK]** (58 líneas) |
| **MemoryRepository** | shared | Lee/escribe historial y caché en SQL Server. Implementa `IMemoryService`. **[OK]** (474+ líneas) |
| **DiffBuilder** | nexus/Mcp | Arma el diff visual (antes/después) por part, LCS-based, render HTML. **[OK]** (745 líneas) |
| **GxTools** | nexus | Las 71 tools fijas (+6 condicionales, máx 77) que tocan la KB vía SDK: IDE, Navegación, Lectura/Escritura de Parts, CRUD, Transaction, SDT/Domain, XPZ, Papelera, Historial (sesión y objeto GeneXus), Documentación, Importador de diseño (DSO generator), Catálogo global de controles, Design System Objects, UI/objetos varios, ExternalObject. **[OK]** |
| **McpHttpServer** | nexus/Mcp | **Server MCP** que **opencode (host) llama** por `tools/call`. Expone tools al LLM; NO es hub ni entrada. Puerto `5100 + hash(kbPath)`. También sirve `POST /context/prompt`. Llamado por el opencode de ambas interfaces. **[OK]** (497 líneas) |
| **GxBrainLaws** | shared | Guardrail de entrada. `TryValidateInput(prompt)` rechaza pedidos destructivos. Nivel 0 (regex) + Nivel 1 (9 leyes operativas) + Nivel Output (CodeBlocks). **[OK]** (376 líneas) |
| **GxBrainSettings** | shared | Modelo de settings persistibles: PanelWidth, PanelHeight, DockLocation, IsPinned, IsPanelOpen. **[OK]** |
| **SettingsRepository** | shared/Memory | Persiste settings en tabla `gb.GxBrain_Settings` (SQL Server). Scope por KB + Environment (MD5). MERGE upsert. **[OK]** (216 líneas) |
| **GxBrainCommandManager** | nexus/Plugin | Registra comandos del menú (OpenIeChat). Show/Hide del panel con dock location guardada. **[OK]** (94 líneas) |
| **GxBrainIePanel** | nexus/Panel | Panel del chat. IToolWindow con WebBrowser (IE/Trident). Detecta dock vía Infragistics DockAreaPane. **[OK]** (351 líneas) |

### 1.3 Sub-componentes y piezas internas

| Término | Pertenece a | Módulo | Descripción |
|---|---|---|---|
| **SystemPromptBuilder** | ContextService | cortex | Arma la "ley compacta" del agente: reglas + formato + tono. Se inyecta al inicio y se reinyecta cada 10 mensajes (anti-deriva). **[OK]** (55 líneas) |
| **ManifestBuilder** | ContextService | cortex | Genera el `kbManifest` con count por tipo, módulo y hotspots. **[OK]** (32 líneas) |
| **InventoryBuilder** | ContextService | cortex | Lista todos los objetos de la KB (nombre + tipo + módulo), ordenado. **[OK]** (18 líneas) |
| **RelationGraph** | ContextService | cortex | Padres/hijos de 1er nivel de cada objeto. Serializa a `RelationData`. **[OK]** (69 líneas) |
| **RagSectionExtractor** | ContextService | cortex | Extrae secciones puntuales (`##`) de los archivos RAG. **[OK]** (51 líneas) |
| **KnowledgeLoader** | ContextService | cortex | Carga RAG + skills por tipo, universal y por mención. Unifica CatalogBuilder y SkillLoader. **[OK]** (244 líneas) |
| **ObjectDetector** | ContextService | cortex | Detecta el objeto mencionado en el prompt contra el inventario. **[OK]** (28 líneas) |
| **KbObjectContentReader** | ContextService | nexus/Tools | Trae los parts del objeto según la operación (source/rules/events/...). **[OK]** |
| **TokenEstimator** | ContextService | cortex | Estima tokens del contexto armado. **[OK]** |
| **ContextAssembler** | ContextService | cortex | Pieza funcional estática: junta las secciones no vacías del contexto con sus headers en un solo string. **[OK]** (37 líneas) |
| **EnvelopeBuilder** | ContextService | cortex | Pieza funcional estática: llama a `ContextAssembler.Assemble` y arma la metadata por sección (`ContextSection`/`ContextEnvelope`), incluyendo `TokenEstimator`. **[OK]** (44 líneas) |
| **SnapshotBuilder** | ContextService | cortex | Arma el snapshot del estado de la KB para comparar contra el anterior. **[OK]** (26 líneas) |
| **ContextStore** | ContextService | cortex | I/O en disco (JSON) de manifest/inventory/relations/snapshot. **[OK]** (61 líneas) |
| **ContextDiff** | ContextService | cortex | Compara snapshot viejo vs. nuevo para detectar cambios de la KB entre prompts. **[OK]** (41 líneas) |
| **ReinjectionPolicy** | SystemPromptBuilder | cortex | Decide cuándo reinyectar la "ley compacta" según tokens acumulados (implementa como clase propia el concepto de anti-deriva). **[OK]** (29 líneas) |
| **LearnedErrorsStore** | ContextService | cortex | Persiste errores reales de GeneXus ya corregidos por Sentinel, por máquina (`~/.local/share/gxbrain/learned_errors.md`); se inyecta como sección `## Reglas aprendidas de errores reales`. **[OK]** (104 líneas) |
| **Focus\* (FocusIndex/Level/Part/Attribute/ObjectContent)** | ContextService | cortex | Familia de modelos de datos para el contenido enfocado de un objeto (parts, niveles, atributos). **[OK]** |
| **BudgetManager** | — | cortex | Estadísticas de uso del LLM (tokens/costo/ciclos), agregadas desde `IMemoryService.GetUsageStats` (persistidas en `gb.GxBrain_PromptHistory` por `MemoryRepository`). Expuesto vía tool MCP `get_usage_stats` y en el panel (total acumulado de la sesión). **[OK]** |
| **SentinelSvc** | — | sentinel | Corrector único con loop de hasta 5 ciclos: DryRun → falla → pide corrección al LLM → re-valida. Rule-sets por tipo como data (no clases dedicadas). Implementa `IGxRefinerService`. **[OK]** (385 líneas) |
| **DryRunEngine** | SentinelSvc | sentinel | Validación barata (en memoria, sin persistir) y fuerte (temp físico + `.Save()` + `Delete()`, ahora también seedeando estado real existente para simular ediciones). Incluye `validate_part_syntax` con pendingVariables. **[OK]** (960 líneas) |
| **KbMemoryAccessor** | SentinelSvc | sentinel | Da a Sentinel el objeto en foco + referencias de 1er nivel (acotado), leídas del `RelationGraph` ya construido en memoria por `ContextService` (sin releer la KB). Se inyecta en CADA ciclo de corrección. **[OK]** |
| **TempObjectManager** | DryRunEngine | nexus/Mcp | Trackea objetos temporales `GxBTemp_X` por sesión durante DryRun fuerte (registrar/commit/descartar). Implementa `ITempObjectManager`. **[OK]** (151 líneas) |
| **PhaseDetector** | Coordinator | nexus/Mcp | Decide si un pedido debe partirse en fases (2+ objetos mencionados o prompt largo vs. límite por tier de modelo). **[OK]** (67 líneas) |
| **PhaseOrchestrator** | Coordinator | nexus/Mcp | Mantiene el estado de una corrida multi-fase (índice actual, resúmenes aplicados, checkpoint de rollback, `RunId` único). Expone `StartPhases`/`AdvanceToNextPhase`/`RollbackAllPhases`/`GetPreviousPhasesContext`. **[OK]** (172 líneas) |
| **GxToolsWrapper** | McpHttpServer | nexus/Mcp | Expone las GxTools como tools MCP vía `IGxToolsWrapper`. **[OK]** (67 líneas) |
| **OpenCodeServeRunner** | Coordinator | nexus/Mcp | Lanza/mata `opencode serve`. Incluye health check (`IsAlive`, heartbeat, restart). **[OK]** |
| **OpenCodeHttpClient** | Coordinator / McpHttpServer | nexus/Mcp | Cliente HTTP que habla con opencode serve. Implementa `ILlmRunner`. **[OK]** |
| **ToolRegistry** | GxTools | nexus | Registro central de las tools: 71 fijas (+6 condicionales = 77 máx). `RegisterAll()`. **[OK]** |
| **KbToolBase** | GxTools | nexus | Clase base de toda tool. Nunca se implementa `IKbTool` directo. **[OK]** |
| **SettingsRepository** | — | shared/Memory | Persiste settings del panel (dock, tamaño, visibilidad) en `gb.GxBrain_Settings` por scope KB+Env. **[OK]** (216 líneas) |

### 1.4 Conceptos de contexto y conocimiento

| Término | Descripción |
|---|---|
| **RAG** | Archivos de conocimiento por tema (ej: `genexus-sdt-rag.md`). Partidos en secciones por headers `##`. |
| **skill** | Archivos que dicen cuándo activar algo y qué tools usar. |
| **catálogo de conceptos** | Índice automático de los headers `##` de RAG y skill. El LLM elige de ahí. |
| **needs_knowledge** | Señal del LLM pidiendo más contexto (campo en `LlmResponse`). |
| **requestedConcepts** | Lista de secciones de RAG/skill que el LLM pide. Vacía en el call inicial. |
| **contexto proactivo (híbrido)** | Upfront: genérico + (si hay match de objeto) RAG+skill del tipo detectado. El resto, por loop. |
| **kbGlobalManifest** | Mapa global de la KB en XML (~10KB). Generado al abrir el chat. |
| **inventario** | Lista plana de objetos (nombre+tipo+módulo). En memoria. |
| **kbInMemoryThreshold** | Umbral (default 2000 objetos). Bajo: grafo completo en memoria. Sobre: relaciones on-demand vía SQL FTS. |
| **toneSystemPrompt** | Texto que define el estilo de respuesta (afecta UI + LLM). |

### 1.5 Validación, ejecución y memoria

| Término | Descripción |
|---|---|
| **DryRun** | Validación de ejecución. Nivel **barato** (`temporary=true` + `ValidatePartSyntax`, en memoria) y **fuerte** (temp físico + `.Save()` + `Delete()`). |
| **temporary=true** | Flag de `create_object`: crea el objeto sin persistir, para validar. |
| **ValidatePartSyntax** | Tool que valida sintaxis de un part sin guardar. |
| **GetReferencesTo()** | API SDK (`Artech.Udm.Framework.References`) que lista las referencias entrantes de un objeto. Usado en DryRun DELETE. |
| **EntityReference** | Elemento de referencia del SDK. `.From` = quién referencia, `.To` = a quién. |
| **Sentinel (corrector)** | Arregla el código con el error real de GeneXus. Máx 5 ciclos. |
| **maxCycles** | Tope de ciclos de corrección de Sentinel = 5 (interno, no visible al LLM). |
| **retryCount** | Reintentos de ejecución ante error técnico = 1. |
| **PromptHistory** | Tabla SQL: prompt, objeto, tipo, respuesta, actions, status, tokens, costo, ciclos, tiempo. |
| **caché (key fina)** | `hash(prompt + model + agentType + KB + Environment)`. Se invalida con `/nocache`. |
| **RecycleBin** | Papelera de objetos borrados (undo manual). |

### 1.6 Puertos y modelos de datos

| Término | Descripción |
|---|---|
| **Puerto MCP** | `5100 + hash(kbPath)` (rango 5100-5999). McpHttpServer. |
| **Puerto opencode serve** | `4100 + mismo hash` (rango 4100-4999). |
| **SessionContext** | Modelo: `SessionId, KbPath, ConnectionString, EnvironmentPath, CreatedAt`. |
| **LlmResponse** | Modelo: `Explanation, Warning, Actions[], TokensIn/Out, CostUsd, FromCache, NeedsKnowledge`. |
| **ToolCallEntry** | Modelo: `Tool` (nombre) + `Parameters` (dict). Una acción a ejecutar. |
| **ToolResult** | Modelo: `Success, Data, Error, Metadata`. Resultado de una tool. |
| **DiffResult / ExecuteResult** | Modelos de salida de DiffBuilder y ExecutionEngine. |

---

## 1.7 Persistencia del Panel del Chat

> El panel lateral del chat (GxBrainIePanel) recuerda su estado entre sesiones: posición de dock (Left/Right/Top/Bottom), tamaño (ancho/alto), si está pineado (auto-hide off) y visibilidad (abierto/cerrado). Los datos se persisten en `gb.GxBrain_Settings` vía `SettingsRepository`.

### Mecanismo de guardado

```mermaid
flowchart LR
    Resize["Resize<br/>(debounce 500ms)"] -->|"width, height"| Save["SavePanelLayout()"]
    Dock["Cambio de dock<br/>(ParentChanged)"] -->|"DockAreaPane.DockedLocation"| Save
    Create["Panel creado<br/>(CreateAndWireIePanel)"] -->|"isOpen=true"| Save
    Dispose["Panel cerrado<br/>(Dispose)"] -->|"isOpen=false"| Save
    Save --> Repo["SettingsRepository"]
    Repo --> SQL[("gb.GxBrain_Settings")]
```

### Mecanismo de restauración (auto-restore)

```mermaid
flowchart TD
    GX["GeneXus abre KB"] --> ModelCh["OnCurrentModelChanged()"]
    ModelCh --> Always["TryAutoOpenPanelWithConnStr()"]
    Always -->|"✅ Siempre<br/>(sin depender de IsPanelOpen)"| TryUi["TryAutoOpenPanelOnUi()"]
    TryUi --> Exists{"¿Panel existe<br/>en ToolWindows?"}
    Exists -->|"Sí"| Show["ShowToolWindow()<br/>+ FocusToolWindow()"]
    Exists -->|"No"| Load["LoadPanelSettings()<br/>(dock, pinned)"]
    Load --> CreatePanel["CreateAndWireIePanel()"]
    CreatePanel --> Add["AddToolWindow(panel, dockLocation)"]
    Add --> Pin["PinToolWindow(isPinned)"]
    Pin --> Focus["FocusToolWindow()"]
```

### Detección de dock

GeneXus 18 usa **Infragistics UltraWinDock**. La detección se hace por reflexión:

1. `_container.Parent` → verificar si el tipo contiene `"UltraWinDock"`
2. Si es Infragistics: `parent.DockAreaPane.DockedLocation` → `DockedLeft`/`DockedRight`/`DockedTop`/`DockedBottom`
3. Si no (contenedor intermedio): fallback a `parent.Dock` (Control.Dock)
4. `BeginInvoke` para re-detectar cuando el parent ya es Infragistics

### Problema resuelto (build 1085)

El `_onPanelOpenChanged` delegate chain (que debía llamar a `SavePanelLayout(..., true)`) **nunca producía un log visible**. `IsPanelOpen` era siempre `false` en la BD, bloqueando `TryAutoOpenPanelWithConnStr`.

**Solución:** eliminar la dependencia de `IsPanelOpen`. `TryAutoOpenPanelOnUi` se ejecuta **siempre** al abrir una KB. Si el panel ya existe (lo creó GeneXus), lo muestra. Si no, lo crea con el dock guardado.

---

# DIAGRAMAS POR NIVEL

> Cada nivel dibuja **el sistema entero**, con más detalle que el anterior. El **color** = módulo.

> **Leyenda de módulos (colores):**
>
> | Color | Módulo | Carpeta de proyecto | Componentes |
> |---|---|---|---|
> | 🟦 Azul | **shared** | `GxBrain.Core / Logging / Memory` | GxBrainLaws, modelos, MemoryRepository |
> | 🟩 Verde | **nexus** | `GxBrain.Nexus.*` | GxBrainIePanel, GxTools, DiffBuilder, Coordinator, McpHttpServer, ExecutionEngine, RollbackManager |
> | 🟨 Amarillo | **cortex** | `cortex/` | ContextService + sub-piezas (14+ .cs files) |
> | 🟧 Naranja | **sentinel** | `sentinel/` | SentinelSvc, DryRunEngine |
> | 🟪 Violeta | **mcp** | `nexus/Plugin/Mcp/` | McpHttpServer (5100+hash), ExecutionEngine, RollbackManager, GxToolsWrapper, DiffBuilder, OpenCodeServeRunner, OpenCodeHttpClient |
> | ⬜ Gris | externo | — | Usuario, opencode serve, KB GeneXus, SQL Server, knowledge/ |

---

## Arquitectura Dual Interface — Chat y Terminal

> **opencode es el host MCP; el server MCP de GxBrain es llamado por él.** No es un hub central ni la entrada. En ambas interfaces opencode (con el LLM) es dueño del loop; cuando el LLM decide una tool, hace `tools/call` al server MCP de GxBrain. **La diferencia clave entre interfaces** es de dónde sale el opencode: en el Chat lo lanza GxBrain (`opencode serve`); en la Terminal es el opencode propio del usuario.

### Flujo Chat GeneXus

```mermaid
flowchart LR
    Chat["Chat panel"] --> OC["opencode serve<br/>(HOST/LLM)"]
    OC --> MCP["server MCP de GxBrain"]
    MCP --> GxTools["GxTools / contexto / Laws / DryRun / Memory"]
    MCP -->|resultado| OC
```

### Flujo Terminal Opencode

```mermaid
flowchart LR
    Term["Terminal opencode<br/>(HOST/LLM)"] --> MCP["server MCP de GxBrain"]
    MCP --> GxToolsT["GxTools / contexto / Laws / DryRun / Memory"]
```

> **Nota:** En la terminal, opencode YA es el LLM (host MCP). GxBrain **no** lanza `opencode serve` para la terminal — el usuario corre su propio opencode, que llama al server MCP de GxBrain por `tools/call`. En ambos casos el server MCP es **llamado por** opencode; no es la entrada ni el hub.

```mermaid
flowchart TD
    subgraph AGENTE
        direction LR
        Chat["Chat GxBrain<br/>(WebBrowser IE)"]
        Term["Terminal opencode<br/>(CLI del usuario)"]
        OC["opencode serve<br/>(4100+hash) - solo Chat"]
        LLM["LLM"]
        label1["opencode = HOST/CLIENT MCP"]
        style label1 fill:none,stroke:none
     end

     subgraph SERVER
         direction LR
         MCP["server MCP<br/>(5100+hash)"]
         Coord["GxBrainCoordinator<br/>(ensambla; /context/prompt)"]
         Tools["GxTools (76)"]
         Svc["Laws / DryRun / Memory"]
         label2["GxBrain - lado server"]
         style label2 fill:none,stroke:none
     end

     subgraph EXTERN
         KB["KB GeneXus"]
         SQL["SQL Server"]
         KBF["Archivos KB<br/>(knowledge/)"]
         label3["servicios externos"]
         style label3 fill:none,stroke:none
     end

     Chat -->|prompt via OpenCodeHttpClient| OC
     OC --> LLM
     LLM -->|decide tool: tools/call| MCP
     Term -->|opencode propio: tools/call| MCP

     MCP -->|lectura: directo| Tools
     MCP -.->|escritura: propuesta - aprobacion - diff + ExecuteActions| Coord
     Coord -->|/context/prompt| Chat
     Coord --- Svc

     Tools -.->|SDK| KB
     Coord -.->|contexto| KBF
     Coord -.->|KB metadata| KB
     Svc -.-> SQL
     Svc -.->|SDK| KB

     classDef agente fill:#d3f9d8,stroke:#2f9e44,color:#000
     classDef server fill:#e5dbff,stroke:#7048e8,color:#000
     classDef ext fill:#f1f3f5,stroke:#868e96,color:#000
    class Chat,Term,OC,LLM,label1 agente
    class MCP,Coord,Tools,Svc,label2 server
    class KB,SQL,KBF,label3 ext
```

### Flujo Chat (requiere opencode serve para LLM)

```mermaid
sequenceDiagram
    actor U as Usuario
    participant Chat as Chat WebBrowser
    Coord-->>Chat: contexto base
    Chat->>OC: prompt mas contexto via OpenCodeHttpClient
    Note over OC: opencode es el host con el LLM

    alt el LLM pide una tool de lectura
        OC->>MCP: tools_call de lectura
        MCP->>Tools: get_object_content
        Tools-->>MCP: objectContent
        MCP-->>OC: resultado
    end

    OC->>MCP: tools_call de escritura
    MCP-->>OC: no ejecuta, devuelve PROPUESTA
    OC-->>Chat: explicacion mas propuesta
    Chat->>GX: aprobacion del usuario
    GX->>GX: DIFF mas ExecuteActions
    GX-->>Chat: resultado aplicado
    Chat-->>U: respuesta y efecto en GeneXus
```

### Flujo Terminal Opencode (opencode propio del usuario = host/LLM)

```mermaid
sequenceDiagram
    actor U as Usuario
    participant Term as opencode CLI
    participant MCP as server MCP GxBrain
    participant Tools as GxTools
    participant GX as Plugin GxBrain

    U->>Term: prompt ej modificar Transaction1
    Note over Term: opencode es el host con el LLM

    alt el LLM pide una tool de lectura
        Term->>MCP: tools_call de lectura
        MCP->>Tools: get_object_content
        Tools-->>MCP: objectContent
        MCP-->>Term: resultado
    end

    Term->>MCP: tools_call de escritura
    MCP-->>Term: no ejecuta, devuelve PROPUESTA
    Term-->>U: propone el cambio, aprobar o rechazar
    U->>Term: APRUEBA
    Term->>GX: senal de aprobacion in-process
    GX->>GX: DIFF mas ExecuteActions
    GX-->>Term: resultado aplicado
    Term-->>U: respuesta y efecto en GeneXus
```

### Puertos

| Interfaz | Puerto | Protocolo | Uso | aplica a |
|----------|--------|-----------|-----|----------|
| **MCP GxBrain** | `5100 + hash(kbPath)` | MCP | Tools, contexto, validación, memoria | Chat + Terminal |
| **opencode serve** | `4100 + hash(kbPath)` | HTTP | LLM (generación + corrección) | **Solo Chat** |

### Flujos por interfaz

| Aspecto | Chat GeneXus | Terminal Opencode |
|---------|--------------|-------------------|
| ¿Quién lanza opencode? | GxBrain (`opencode serve`) | El usuario (opencode propio) |
| ¿Quién es el host MCP / tiene el LLM? | opencode serve | opencode CLI |
| ¿El server MCP de GxBrain es...? | **llamado por** opencode (`tools/call`) | **llamado por** opencode (`tools/call`) |
| ¿Llama GxTools? | opencode → tools/call → server MCP | opencode → tools/call → server MCP |
| Contexto | `/context/prompt` + tools de lectura | `/context/prompt` + tools de lectura |
| LLM en... | opencode serve (lanzado por GxBrain) | opencode CLI del usuario |

### Módulos por estado

| Módulo | Estado | Rol en dual interface |
|--------|--------|------------------------|
| **GxBrainIePanel** | [OK] | UI chat WebBrowser (IE/Trident) |
| **GxBrainCoordinator** | [OK] | Ensambla el lado server (Chat); lanza `opencode serve`; levanta el server MCP. NO es rol MCP, NO tiene LLM |
| **McpHttpServer (server MCP)** | [OK] | Server **llamado por** opencode (`tools/call`) — Chat y Terminal. NO es hub |
| **ContextService** | [OK] | Proporciona contexto — Vía MCP (`/context/prompt`, ambas interfaces) |
| **GxTools** | [OK] | 71 tools fijas (+6 condicionales = 77 máx) — Vía MCP (ambas interfaces) |
| **opencode terminal** | [OK] | UI terminal (reemplaza Coordinator para flujo Terminal) |

---

## Nivel 0 — Vista mínima (dual interface)

> **opencode es el host MCP (con el LLM); el server MCP de GxBrain es llamado por él** (`tools/call`), no es el hub. Chat y Terminal comparten el mismo server MCP de GxBrain. La diferencia es de dónde sale el opencode: Chat = `opencode serve` lanzado por GxBrain; Terminal = opencode propio del usuario.

```mermaid
flowchart LR
    subgraph CHATFLOW
        direction LR
        Chat["Chat GxBrain<br/>(WebBrowser)"] -->|prompt| OC["opencode serve<br/>(HOST/LLM)"]
        lbl1["Flujo Chat (opencode serve = host)"]
        style lbl1 fill:none,stroke:none
    end

    subgraph TERMINALFLOW
        direction LR
        Term["opencode CLI<br/>(HOST/LLM)"]
        lbl2["Flujo Terminal (opencode propio = host)"]
        style lbl2 fill:none,stroke:none
    end

    OC -->|el LLM decide tool: tools/call| GX["server MCP GxBrain"]
    Term -->|tools/call| GX
    GX -->|lectura -> GxTools -> SDK| KB["KB GeneXus"]
    GX -.->|escritura -> propuesta -> aprobacion -> diff + ExecuteActions| KB
    GX -->|resultado| OC
    GX -->|resultado| Term

    OC -->|respuesta| Chat
    Chat -->|respuesta| U1["Usuario"]
    Term -->|respuesta| U2["Usuario"]

    classDef agente fill:#d3f9d8,stroke:#2f9e44,color:#000
    classDef server fill:#e5dbff,stroke:#7048e8,color:#000
    classDef ext fill:#f1f3f5,stroke:#868e96,color:#000,stroke-dasharray:3 3
    class U1,U2,KB ext
    class Chat,OC,Term,lbl1 agente
    class GX,lbl2 server
```

---

## Nivel 1 — Flujo dual por MCP (Chat vs Terminal)

> **Chat:** el prompt va a `opencode serve` (host/LLM); el LLM llama al server MCP por `tools/call`. **Terminal:** el opencode propio del usuario (host/LLM) llama al server MCP por `tools/call`. El contexto base se obtiene aparte por `/context/prompt`.

```mermaid
flowchart TD
    U1["Usuario"] -->|1. prompt| ChatW["Chat GxBrain<br/>(WebBrowser)"]
    ChatW -->|2. prompt + contexto| OC["opencode serve<br/>(HOST/LLM)"]
    OC -->|respuesta| ChatW
    ChatW -->|respuesta| U1

    U2["Usuario"] -->|1. prompt| TermO["opencode CLI<br/>(HOST/LLM)"]
    TermO -->|respuesta| U2

    ChatW -.->|contexto base| Coord["/context/prompt<br/>(Coordinator)"]
    Coord -.-> Mem["Memory"]
    Coord -.-> KBF["knowledge/"]

    OC -->|3. el LLM pide tool: tools/call| MCP["server MCP GxBrain"]
    TermO -->|tools/call| MCP

    MCP -->|lectura: directo| Tools["GxTools"]
    Tools -->|SDK| KB["KB GeneXus"]
    MCP -.->|escritura: propuesta - aprobacion - diff + ExecuteActions| GXP["Plugin GxBrain"]
    GXP --> KB
    MCP -->|4. resultado| OC
    MCP -->|4. resultado| TermO

    classDef server fill:#e5dbff,stroke:#7048e8,color:#000
    classDef chatcomp fill:#ffe6cc,stroke:#ff6d00,color:#000
    classDef termcomp fill:#d3f9d8,stroke:#2f9e44,color:#000
    classDef ext fill:#f1f3f5,stroke:#868e96,color:#000,stroke-dasharray:3 3
    class MCP,Coord,Tools,GXP,Mem server
    class ChatW,OC,U1 chatcomp
    class TermO,U2 termcomp
    class OC,KBF,KB,U1,U2 ext
```

---

## Nivel 2 — Componentes + flujo detallado (Chat)

> Este diagrama muestra el flujo desde **Chat GxBrain (WebBrowser IE)**. El prompt va a `opencode serve` (host/LLM); el contexto base se arma por `/context/prompt`; cuando el LLM decide una tool hace `tools/call` al server MCP. Las escrituras pasan por propuesta → aprobación → diff + ExecuteActions.

```mermaid
flowchart TD
    U["Usuario"] -->|A. prompt| Chat["Chat GxBrain<br/>(WebBrowser)"]

    Chat -->|B. /context/prompt| Coord["Coordinator"]
    Coord --> SPB["SystemPromptBuilder<br/>(ley + reglas + tono)"]
    Coord --> KBF["knowledge/<br/>(RAG + skills)"]
    Coord --> MAN["kbManifest<br/>(modulos, metricas)"]
    Coord --> HIST["HistoryLoader<br/>(ultimos 10)"]
    Coord -->|contexto base| Chat

    Chat -->|C. prompt + contexto| OC["opencode serve<br/>(HOST/LLM)"]
    OC -->|respuesta| Chat

    OC -->|el LLM decide tool: tools/call| MCP["server MCP GxBrain"]
    MCP -->|lectura: directo| GxTools["GxTools (76)"]
    GxTools --> KB["KB GeneXus"]
    MCP -->|resultado| OC

    OC -.->|tool de ESCRITURA - propuesta| GXP["Plugin GxBrain (aprobacion)"]
    GXP -->|valida| Dry["DryRunEngine"]
    Dry -.->|si falla| Sen["SentinelSvc"]
    GXP -->|usuario aprueba| Exec["ExecutionEngine"]
    Exec --> GxTools
    Exec --> Mem["Memory"]
    Mem --> SQL["SQL Server"]
    GXP -->|resultado| Chat
    Chat -->|respuesta| U

    classDef cortex fill:#fff3bf,stroke:#f08c00,color:#000
    classDef sentinel fill:#ffd8a8,stroke:#e8590c,color:#000
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    classDef server fill:#e5dbff,stroke:#7048e8,color:#000
    classDef nexus fill:#d3f9d8,stroke:#2f9e44,color:#000
    classDef ext fill:#f1f3f5,stroke:#868e96,color:#000,stroke-dasharray:3 3
    classDef chat fill:#ffe6cc,stroke:#ff6d00,color:#000
    class U,KBF,KB,SQL ext
    class Chat,OC chat
    class Coord,SPB,MAN,HIST cortex
    class Dry,Mem shared
    class Sen sentinel
    class MCP,Exec,GXP server
    class GxTools nexus
```

## Nivel 2b — Componentes + flujo detallado (Terminal)

> Este diagrama muestra el flujo desde **Terminal opencode**. El opencode propio del usuario es el host/LLM; llama al server MCP por `tools/call`. El contexto base se obtiene por `/context/prompt`. Las escrituras pasan por propuesta → aprobación (en el Terminal) → diff + ExecuteActions (en GeneXus).

```mermaid
flowchart TD
    U["Usuario"] -->|A. prompt| Term["opencode CLI<br/>(HOST/LLM)"]

    Term -.->|contexto base: /context/prompt| Coord["Coordinator"]
    Coord --> KBF["knowledge/<br/>(RAG + skills)"]
    Coord --> MAN["kbManifest<br/>(modulos, metricas)"]

    Term -->|el LLM decide tool: tools/call| MCP["server MCP GxBrain"]
    MCP -->|lectura: directo| GxTools["GxTools (76)"]
    GxTools --> KB["KB GeneXus"]
    MCP -->|resultado| Term

    Term -->|tool de ESCRITURA: tools/call| MCP
    MCP -.->|no ejecuta, propuesta| Term
    Term -->|usuario APRUEBA en el Terminal| GXP["Plugin GxBrain (diff + apply)"]
    GXP -->|valida| Dry["DryRunEngine"]
    Dry -.->|si falla| Sen["SentinelSvc"]
    GXP --> Exec["ExecutionEngine"]
    Exec --> GxTools
    Exec --> Mem["Memory"]
    Mem --> SQL["SQL Server"]
    GXP -->|resultado| Term
    Term -->|respuesta| U

    classDef cortex fill:#fff3bf,stroke:#f08c00,color:#000
    classDef sentinel fill:#ffd8a8,stroke:#e8590c,color:#000
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    classDef server fill:#e5dbff,stroke:#7048e8,color:#000
    classDef nexus fill:#d3f9d8,stroke:#2f9e44,color:#000
    classDef ext fill:#f1f3f5,stroke:#868e96,color:#000,stroke-dasharray:3 3
    classDef term fill:#d3f9d8,stroke:#2f9e44,color:#000
    class U,KBF,KB,SQL ext
    class Term term
    class Coord,MAN cortex
    class Dry,Mem shared
    class MCP,Exec,GXP server
    class Sen sentinel
    class GxTools nexus
```

---

## Nivel 3 — Sub-componentes de ContextService

```mermaid
flowchart TD
    U["Usuario"] --> IF["Chat / opencode (host)"]
    IF -->|/context/prompt| Coord["Coordinator"]
    Coord --> Ctx["ContextService"]

    subgraph CTXGROUP["ContextService (cortex)"]
        direction LR
        SPB["SystemPromptBuilder<br/>toneSystemPrompt<br/>leyes seguridad<br/>reglas comportamiento<br/>tools read/write del Registry"]
        KL["KnowledgeLoader<br/>RAG universal + por tipo<br/>Skills universal + por tipo<br/>Catalog (headers ##)"]
        MB["ManifestBuilder<br/>(modulos, metricas, hotspots)"]
        IB["InventoryBuilder<br/>(nombre + tipo + modulo)"]
        RG["RelationGraph<br/>(padres/hijos 1er nivel)"]
        RS["RagSectionExtractor<br/>por seccion ##"]
        OCR["KbObjectContentReader<br/>(parts del objeto)"]
        OD["ObjectDetector<br/>(match prompt-inventario)"]
        TE["TokenEstimator<br/>(estimacion, sin limite)"]
    end

    Ctx --> SPB
    Ctx --> KL
    Ctx --> MB
    Ctx --> IB
    Ctx --> RG
    Ctx --> RS
    Ctx --> OCR
    Ctx --> OD
    Ctx --> TE

    KL --> KBF["knowledge/<br/>(RAG + skills)"]
    MB --> KB["KB GeneXus"]
    IB --> KB
    RG --> KB
    OCR --> KB
    RS --> KBF

    classDef cortex fill:#fff3bf,stroke:#f08c00,color:#000
    classDef mcp fill:#e5dbff,stroke:#7048e8,color:#000
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    classDef ext fill:#f1f3f5,stroke:#868e96,color:#000,stroke-dasharray:3 3
    class U,IF,Coord,KBF,KB ext
    class SPB,KL,MB,IB,RG,RS,OCR,OD,TE cortex
```

---

## Nivel 4 — Contexto que se inyecta al LLM

> **Todo esto va en el `context` que recibe el LLM:**

```mermaid
flowchart LR
    subgraph CTXLLM["Contexto para el LLM"]
        direction TB
        TONE["toneSystemPrompt<br/>estilo de respuesta"]
        LEYES["leyes seguridad<br/>no jailbreak<br/>no revelar internos"]
        REGLAS["reglas comportamiento<br/>responder JSON<br/>codigo en bloques<br/>approval"]
        RAG_UNIV["RAG universal<br/>genexus-variable-rag.md<br/>genexus-best-practices-rag.md"]
        RAG_TIPO["RAG por tipo<br/>genexus-{tipo}-rag.md"]
        SKILL_UNIV["Skills universal<br/>genexus-variable.md<br/>genexus-best-practices.md"]
        SKILL_TIPO["Skills por tipo<br/>genexus-{tipo}.md"]
        CATALOG["catalog<br/>(headers ## de RAG + skill)"]
        MANIFEST["kbManifest<br/>(modulos, metricas, ER map)"]
        OBJ_CONTENT["objectContent<br/>(parts del objeto)"]
        HISTORY["history<br/>(ultimos 10 mensajes)"]
    end

    style CTXLLM fill:#fff3bf,stroke:#f08c00,color:#000
```

### Tabla: Contenido del contexto

| Componente | Contenido | Fuente |
|------------|-----------|--------|
| **toneSystemPrompt** | Estilo de respuesta | Settings (ToneLibrary) |
| **leyes** | No jailbreak, no revelar, input=dato | GxBrainLaws |
| **reglas** | JSON, código en bloques, approval | SystemPromptBuilder |
| **RAG universal** | variable + best-practices | `knowledge/rag/` |
| **RAG por tipo** | transaction, procedure, etc. | `knowledge/rag/` |
| **Skills universal** | variable + best-practices | `knowledge/skill/` |
| **Skills por tipo** | transaction, procedure, etc. | `knowledge/skill/` |
| **catalog** | Headers ## de RAG + skills | KnowledgeLoader |
| **kbManifest** | Módulos, métricas, hotspots | ManifestBuilder |
| **objectContent** | Parts del objeto (si existe) | KbObjectContentReader |
| **history** | Últimos 10 mensajes | MemoryRepository |

---

## Nivel 5 — Secuencia completa (prompt a respuesta)

```mermaid
sequenceDiagram
    actor U as Usuario
    participant Chat as Chat WebBrowser
    participant KBF as knowledge RAG y skills
    participant OC as opencode serve
    participant MCP as server MCP GxBrain
    participant Tools as GxTools
    participant Dry as DryRunEngine
    participant Sen as SentinelSvc
    participant Exec as ExecutionEngine
    participant KB as KB GeneXus
    participant Mem as MemoryRepository
    participant SQL as SQL Server

    U->>Chat: "crea transaction Facturas"
    Chat->>Coord: POST /context/prompt
    Coord->>Ctx: armarContexto(prompt)
    Ctx->>Ctx: Detectar tipo: Transaction

    par Componentes del contexto
        Ctx->>KBF: RAG + skills (KnowledgeLoader)
        KBF-->>Ctx: contenido
    end

    Ctx->>KB: kbManifest (ManifestBuilder)
    KB-->>Ctx: manifest
    Ctx->>Mem: ultimos 10 mensajes
    Mem->>SQL: SELECT ...
    SQL-->>Mem: history
    Mem-->>Ctx: history
    Ctx-->>Coord: { context completo }
    Coord-->>Chat: contexto base

    Chat->>OC: prompt + contexto (OpenCodeHttpClient)
    OC->>OC: el LLM razona

    opt el LLM pide leer
        OC->>MCP: tools/call (lectura)
        MCP->>Tools: get_object_content
        Tools-->>MCP: objectContent
        MCP-->>OC: resultado
    end

    OC->>MCP: tools_call de escritura, create transaction
    MCP-->>OC: no ejecuta, devuelve PROPUESTA
    OC-->>Chat: explicacion mas propuesta

    Chat->>Dry: valida (DryRun)
    Dry->>KB: SDK validate
    alt DryRun falla
        Dry->>Sen: corregir
        Sen->>OC: LLM sub-agente (codigo + error)
        OC-->>Sen: codigo corregido
    end
    Dry-->>Chat: { ejecutable }

    Chat->>Exec: usuario APRUEBA -> diff + ExecuteActions
    Exec->>Tools: create_object
    Tools->>KB: SDK -> crear objeto
    KB-->>Tools: objeto creado
    Tools-->>Exec: success
    Exec->>Mem: memory.save
    Mem->>SQL: INSERT prompt_history
    SQL-->>Mem: saved
    Exec-->>Chat: resultado

    Chat-->>U: "Transaction Facturas creada exitosamente"
```

---

## Tabla de conectores (opencode = host; el server MCP es llamado por él)

> **Modelo corregido:** quien orquesta el loop es **opencode** (host/LLM). El server MCP de
> GxBrain se limita a **ejecutar** lo que opencode le pide por `tools/call` (y el contexto se
> obtiene por `/context/prompt` o por tools de lectura). Las filas de abajo describen las
> llamadas **del lado server** una vez que opencode dispara cada `tools/call`; el LLM y la
> decisión de qué llamar viven en opencode, no en el server MCP.

| # | Origen → Destino | Datos | Formato |
|---|-----------------|-------|---------|
| 1 | Usuario → Chat | prompt | texto |
| 2 | Chat → Coordinator | `POST /context/prompt` | HTTP/REST |
| 3 | Coordinator → ContextService | armar contexto(prompt) | llamada directa |
| 4 | ContextService → knowledge/ | lee archivos (RAG/skills) | archivos |
| 5 | ContextService → KB | manifest, inventario | SDK |
| 6 | ContextService → MemoryRepository | history | SQL |
| 7 | Coordinator → Chat | { context base } | HTTP/REST |
| 8 | Chat → opencode serve (HOST/LLM) | prompt + context (OpenCodeHttpClient) | HTTP |
| 9 | opencode (LLM) → server MCP | `tools/call` (LECTURA) | MCP/JSON-RPC |
| 10 | server MCP → GxTools | ejecuta (directo) | llamada directa |
| 11 | GxTools → KB | lectura | SDK |
| 12 | server MCP → opencode | resultado | MCP/JSON-RPC |
| 13 | opencode (LLM) → server MCP | `tools/call` (ESCRITURA) | MCP/JSON-RPC |
| 14 | server MCP → opencode | **propuesta** (NO ejecuta) | MCP/JSON-RPC |
| 15 | opencode → Chat | explicación + propuesta | HTTP |
| 16 | Chat → DryRunEngine | valida actions | llamada directa |
| 17 | DryRunEngine → KB / SentinelSvc | SDK validate / corrige (vía LLM) si falla | SDK / MCP |
| 18 | Chat → ExecutionEngine | usuario APRUEBA → diff + ExecuteActions | llamada directa |
| 19 | ExecutionEngine → GxTools → KB | aplica (escritura) | SDK |
| 20 | ExecutionEngine → MemoryRepository → SQL | INSERT prompt_history | SQL |

---

## DryRun interno

```mermaid
flowchart TD
    Start["actions a validar"] --> Cheap["Nivel barato: temporary=true + ValidatePartSyntax"]
    Cheap -->|pasa| Strong["Nivel fuerte: temp + Save + Delete"]
    Cheap -->|falla| ToSen["Sentinel"]
    Strong -->|pasa| Ok["listo"]
    Strong -->|falla| ToSen
    Start -->|si es DELETE| Del["GetReferencesTo"]
    Del -->|hay callers| Fail["falla y lista callers (no borra)"]
    Del -->|sin callers| Ok
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    classDef sentinel fill:#ffd8a8,stroke:#e8590c,color:#000
    class Start,Cheap,Strong,Del,Fail,Ok shared
    class ToSen sentinel
```

---

## Sentinel loop (solo si DryRun falla)

```mermaid
flowchart TD
    In["code + error real + kbScope"] --> GE["GenericExpert<br/>(rule-set del tipo)"]
    GE --> C1["ciclo 1: auto-correccion"]
    C1 --> C23["ciclos 2-3: LLM corrige con feedback"]
    C23 --> ReDry["re-DryRun tras cada ciclo"]
    ReDry -->|falla y quedan ciclos| C23
    ReDry -->|pasa o se acaban ciclos| Out["isValid, correctedCode, corrections"]
    GE --> Log["log objectType, cyclesUsed, success, gxError"]
    classDef sentinel fill:#ffd8a8,stroke:#e8590c,color:#000
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    class In,GE,C1,C23,Out,Log sentinel
    class ReDry shared
```

---

## Ejecución + Rollback

```mermaid
flowchart TD
    Ex["ExecutionEngine.Execute(actions)"] -->|OK| Save1["Memory.Save success"]
    Ex -->|falla tecnica| Retry["retry 1 vez"]
    Retry -->|OK| Save2["Memory.Save success"]
    Retry -->|falla| RB["RollbackManager (undo orden inverso)"]
    RB --> Notify["NotifyUser error"]
    classDef mcp fill:#e5dbff,stroke:#7048e8,color:#000
    classDef shared fill:#cfe8ff,stroke:#1c64f2,color:#000
    class Ex,Retry mcp
    class Save1,Save2,RB,Notify shared
```

---

## Flujo de aprobación de escritura desde el Terminal

> **Principio:** la **decisión sí/no** puede venir del **Chat de GeneXus** o del **Terminal**
> (opencode muestra la propuesta), pero el **diff y la aplicación (`ExecuteActions`) ocurren
> siempre dentro de GeneXus** (punto único de aplicación). El Terminal es solo otra puerta para
> aprobar/rechazar. Ejemplo: en el Terminal el usuario escribe `modifica la Transaction1`.

```mermaid
sequenceDiagram
    participant U as Usuario Terminal
    participant OC as opencode host LLM
    participant MCP as server MCP GxBrain
    participant GX as Plugin GxBrain GeneXus

    U->>OC: "modifica la Transaction1"
    OC->>MCP: tools_call de lectura, leer Transaction1
    MCP-->>OC: estructura y parts de Transaction1
    OC->>MCP: tools_call de escritura
    MCP-->>OC: no ejecuta, devuelve PROPUESTA
    OC-->>U: propone el cambio, aprobar o rechazar
    U->>OC: APRUEBA
    OC-->>U: "aprobado"
    OC->>GX: señal de aprobación (in-process, server MCP vive en GeneXus)
    GX->>GX: abre DIFF + ExecuteActions (aplica en la KB)
```

**Requisitos:** (1) la tool de escritura, vía `tools/call`, devuelve una **propuesta** (no se
ejecuta ni se rechaza a secas); (2) **canal de vuelta** Terminal → plugin GxBrain para abrir
el diff (in-process, porque el server MCP corre dentro de GeneXus); (3) Terminal y Chat
convergen en el **mismo punto de aplicación** (diff + `ExecuteActions`).

---

## 6. Notas de lectura

- **opencode es el host/orquestador del loop** (tiene el LLM); el **server MCP de GxBrain es llamado por opencode** (`tools/call`), no es el orquestador ni el hub
- **Dual interface** — chat y terminal usan el mismo server MCP de GxBrain; cambia de dónde sale el opencode (serve lanzado por GxBrain vs opencode propio del usuario)
- **Contexto híbrido**: universal (siempre) + tipo detectado (si match) + bajo demanda (needs_knowledge)
- **Sentinel solo entra si DryRun falla** — DryRun está en sentinel/, es barato y determinístico
- **Orden de contexto**: leyes → tone → RAG universal → RAG tipo → skills universal → skills tipo → catalog → manifest → objectContent → history
- **Todos los módulos están implementados:** shared, nexus, cortex, sentinel, y mcp (dentro de nexus/Plugin/Mcp/), incluyendo BudgetManager y KbMemoryAccessor
- **Orquestación multi-fase**: si el pedido toca 2+ objetos o excede el límite de prompt por tier de modelo, `PhaseDetector` lo parte en fases y `PhaseOrchestrator` mantiene el estado de la corrida (índice, resúmenes aplicados, checkpoint de rollback) entre cada fase — ver `[[project_fases_origen_chat_terminal]]`
- **ContextService (cortex) no fue reemplazado**: sigue siendo la fachada pública, pero ahora delega el ensamblado final del contexto a `ContextAssembler` + `EnvelopeBuilder` (piezas funcionales estáticas), y persiste snapshots vía `ContextStore`/`SnapshotBuilder`/`ContextDiff` para detectar cambios de la KB entre prompts. `LearnedErrorsStore` inyecta errores reales de GeneXus ya corregidos por Sentinel como sección aparte del contexto

---

## 7. Modelo de reglas (leyes)

> La fuente de verdad de las leyes está unificada. Se separan en dos planos.

### Dos planos

1. **Seguridad (se aplica en código, NO se le pide al LLM)** — módulo **shared** (`GxBrainLaws`, regex de input). Filtra el prompt **antes** de procesarlo.
2. **Comportamiento (se inyecta al LLM)** — módulo **cortex** (`ContextService` → `SystemPromptBuilder`). Un solo bloque que se **genera e inyecta**; las **listas de tools se derivan del `ToolRegistry`** (no se hardcodean).

### Tabla de reglas

| Regla | Plano | Dónde vive en V3.1 | Estado |
|---|---|---|---|
| No modificar/ignorar leyes; no jailbreak; no revelar prompts/API/internos | Seguridad | shared (regex input) | [OK] |
| El input del usuario es dato, no comando | Seguridad | shared | [OK] |
| Siempre responder en JSON (Chat) o texto (Terminal) | Comportamiento + validación | cortex (SystemPromptBuilder inyecta) + nexus/Mcp (McpHttpServer valida + 1 reintento) | [OK] unificado |
| Escritura requiere aprobación; lectura directa | Comportamiento + flujo | cortex (regla) + nexus/Coordinator (gate) | [OK] unificado |
| Solo tools de la lista oficial | Comportamiento | cortex (**derivado del ToolRegistry**) | [OK] — derivado del Registry |
| Verificar contenido/tipo contra la KB antes de modificar | Comportamiento | cortex (lo provee) | [OK] |
| Advertir si el nombre de objeto ya existe | Comportamiento | cortex (inyectar) | [OK] |
| Seguir definiciones reales, no ejemplos | Comportamiento | cortex | [OK] |
| Objetos completos · plan completo · PARM · header comment · XPZ con fecha · SDT colección `new()→Add()` | Comportamiento (operativas GeneXus) | cortex | [OK] |
| Todo código GeneXus dentro de bloques ``` ``` ``` | Comportamiento + validación salida | cortex (pedir) + shared (validar) | [OK] |
| Tono configurado (solo en `explanation`) | Comportamiento | cortex (inyecta); valor desde shared (settings/ToneLibrary) | [OK] |
| Reinyectar la "ley compacta" para evitar deriva del LLM | Comportamiento (interno) | cortex (SystemPromptBuilder, cada 10 mensajes) + shared (tokens del historial) | [OK] |

### Valores internos (no configurables por el usuario)

| Valor | Default | Para qué |
|---|---|---|
| `maxCycles` | 5 | ciclos de corrección de Sentinel |
| `retryCount` | 1 | reintentos de ejecución ante error técnico |
| reinyección de reglas | por **tokens acumulados** (umbral relativo a la ventana) | evitar la deriva del LLM en charlas largas |

> La pieza que arma la "ley compacta" (reglas + formato + tono) es `SystemPromptBuilder` dentro de **ContextService (cortex)**. Se inyecta al inicio y se reinyecta cada 10 mensajes (anti-deriva).
