# Sentinel

Componente de validación y auto-corrección de GxBrain. Vive en `Plugins/src/sentinel/`.

## Responsabilidad

Sentinel valida, antes de que un plan de cambios llegue a la KB real, que el código
GeneXus generado por el LLM efectivamente compile/valide contra el SDK real. Si la
validación falla, usa el LLM para corregir el código con el error real de GeneXus como
guía, y reintenta, hasta un máximo de ciclos.

Qué SÍ hace:
- Ejecutar el plan (create/add/set_part_content/etc.) contra objetos temporales
  (`GxBTmp_...`) o, en un subconjunto acotado de casos, contra la KB real de forma
  reversible, para obligar a GeneXus a validar de verdad (no una heurística de texto).
- Pedirle al LLM que corrija el código cuando la validación falla, con el error real de
  GeneXus, el rule-set del tipo de objeto y el RAG/skill correspondiente.
- Detectar estancamiento (mismo error repetido, misma corrección repetida) para no
  agotar ciclos completos sin ninguna chance real de converger distinto.
- Persistir reglas generales aprendidas de errores reales corregidos, para consultarlas
  en pedidos futuros similares.
- Revertir cualquier cambio real que haya comprometido contra la KB si el plan completo
  termina no validando.

Qué NO hace (responsabilidad de `nexus`):
- No decide si el usuario aprueba o rechaza el plan — eso es de `GxBrainCoordinator` /
  el panel.
- No aplica el plan definitivo contra la KB real del usuario (eso es `ExecutionEngine`,
  en `nexus`) — solo valida y, si hace falta, corrige el JSON de acciones antes de que
  `nexus` lo aplique.
- No arma el contexto/RAG que se le da al LLM en la conversación principal — eso es de
  `cortex`. Sentinel solo consulta el RAG/skill puntual del tipo de objeto en el
  momento de corregir.
- No decide el rollback del plan aplicado ya aprobado por el usuario (eso vive en
  `nexus`, `RollbackManager`) — el rollback interno de Sentinel es solo de lo que él
  mismo comprometió durante su propia validación.

## Estructura

Un único proyecto: `GxBrain.Sentinel.Refiner` (`RootNamespace`: `GxBrain.Sentinel`).

```
src/sentinel/GxBrain.Sentinel.Refiner/
├── GxBrain.Sentinel.Refiner.csproj
├── SentinelSvc.cs                       — corrector: ciclo de corrección con el LLM (IGxRefinerService)
├── KbMemoryAccessor.cs                   — IKbMemoryAccessor: relaciones de 1er nivel del objeto en foco
└── Execution/
    ├── DryRunEngine.cs                  — motor de validación fuerte (ValidateStrong) y sus estructuras
    ├── DryRunEngine.Validation.cs       — nivel barato de validación (Validate / validate_part_syntax)
    ├── DryRunEngine.Seeding.cs          — siembra el objeto temporal con el estado real (para modificaciones)
    └── DryRunEngine.Remapping.cs        — reescritura de referencias a nombres temporales dentro del código
```

No hay proyecto `*.Test` dedicado a sentinel: sus escenarios (dry-run barato/fuerte,
Sentinel end-to-end) se cubren en `GxBrain.Nexus.Tools.Test\Mcp\WritePipelineTests.cs`,
que instancia `DryRunEngine` y `SentinelSvc` directamente para probar el pipeline de
escritura completo.

`LearnedErrorsStore` (que Sentinel invoca para persistir reglas aprendidas) NO vive en
`sentinel` sino en `cortex` (`src/cortex/GxBrain.Cortex/Context/LearnedErrorsStore.cs`) —
Sentinel solo lo consume vía `LearnedErrorsStore.RecordRule` / `RecordError`.

## Infraestructura (.csproj)

- Target `net48`, `PlatformTarget=x86`, `LangVersion=latest`.
- Paquete NuGet: `Newtonsoft.Json 13.0.3` (parseo de `LlmResponse`/`ToolCallEntry` y de
  los `JObject` que devuelven las tools).
- Referencias a proyectos:
  - `GxBrain.Core` (interfaces `IGxRefinerService`, `IKbMemoryAccessor`,
    `IGxToolsWrapper`, `ILlmRunner`; modelos `SessionContext`, `ToolCallEntry`,
    `RefinerResult`, `DryRunResult`, `LlmRunOptions`, `LlmResponse`).
  - `GxBrain.Logging` (`GxLogger.For<T>()`).
  - `GxBrain.Cortex` (`ContextService`, para `KbMemoryAccessor`, y `IKnowledgeLoader`
    para el RAG/skill del corrector).

## El ciclo real: DryRun + corrección

### 1. DryRunEngine — dos niveles de validación

**Nivel barato (`Validate`, en `DryRunEngine.Validation.cs`)**: sin crear ningún objeto
temporal. `create_object` se invoca con `temporary=true` (en memoria, sin Save real);
código de rules/events/parts se valida vía `validate_part_syntax`, incluyendo un
`pendingVariables` con las variables que el propio plan declara (para no rechazar
código que referencia una variable que el mismo plan crea). Rechaza además cualquier
nombre de tool no registrado en `IGxToolsWrapper.GetAvailableToolNames()` (alucinación
del modelo). Se usa como respaldo cuando no se puede resolver el `objectType` real de un
grupo de acciones sin `create_object`.

**Nivel fuerte (`ValidateStrong`, en `DryRunEngine.cs`)**: crea objetos temporales
(prefijo `GxBTmp_`, 7 caracteres) y aplica sobre ellos TODO el plan agrupado por
`objectName`, incluyendo un `Save()` real contra el SDK de GeneXus. Al terminar, borra
los temporales. Pasos:

1. **Agrupar** las acciones por `objectName` (acciones sin `objectName` → "huérfanas",
   se validan por el nivel barato).
2. **Dependencias reales** (`IsRealDependencyEligible` / `TryValidateAndCommitRealDependency`):
   grupos que son EXCLUSIVAMENTE `add_transaction_attribute` y/o
   `update_object_property` sobre un objeto YA EXISTENTE (sin `create_object`) se
   validan en su propio temporal aislado y, si pasan, se comprometen de inmediato contra
   la KB REAL (con su nombre real), antes de tocar el resto del plan. Esto resuelve el
   caso "A depende de B que depende de C": el atributo nuevo de una Transaction
   existente queda disponible de verdad para el código de un Procedure nuevo del mismo
   plan, sin simulación cruzada. Si CUALQUIER otro grupo del plan falla después, todo lo
   comprometido acá se revierte (`RollbackRealDependencyCommits`): el plan es todo o
   nada.
3. **Pasada 1 (metadata)**: para cada grupo restante (simulado), crea el temporal, lo
   siembra con el estado real si es una modificación (`SeedTemporaryWithExistingState`,
   en `DryRunEngine.Seeding.cs`: copia variables, niveles de Transaction/BC y parts de
   código existentes), y aplica solo `add_variable` / `add_transaction_attribute` /
   `add_transaction_level` / `add_sdt_item` / `add_sdt_variable` (`MetadataTools`). El
   temporal queda vivo (no se borra) para que otro grupo simulado del mismo plan pueda
   referenciarlo.
4. **Pasada 2 (código)**: recién acá se aplica `SourcePart` → `EventsPart` → `RulesPart`
   (orden fijo, `PartApplyOrder`) y `add_rule`/`add_event`, con las referencias a
   objetos/atributos de otros grupos del mismo plan reescritas a sus nombres temporales
   (`RemapName`, `RemapAttributeReferences`, `RemapObjectReferences`, en
   `DryRunEngine.Remapping.cs`).
5. **Limpieza final**: borra todos los temporales (reintentando varias vueltas si un
   temporal depende de otro del mismo plan que se borra primero) y sus atributos
   globales auto-generados. Los mensajes de error se sanean (`SanitizeTempName`) para
   que el modelo nunca vea el nombre interno `GxBTmp_...`.
6. `result.Executable = result.Errores.Count == 0`.

Optimización de reuso: `ValidateStrong` acepta un `previousResult` (la corrida anterior
de un ciclo de Sentinel); un grupo cuyas acciones tengan el mismo hash
(`ComputeGroupHash`) que en esa corrida anterior se saltea por completo (no recrea ni
destruye su temporal), reusando el resultado ya conocido.

Concurrencia: un `ConcurrentDictionary<string, object>` de locks por nombre de temporal
(`GetTempLock`) serializa validaciones concurrentes sobre el MISMO objeto sin bloquear
la validación de objetos distintos.

### 2. SentinelSvc — el corrector

`SentinelSvc.Refine(...)` entra SOLO cuando el DryRun ya falló (no valida por sí mismo).
Ciclo (método `Refine`, límite `MaxCycles = 5`):

1. Extrae las acciones (`ExtractActions`) de la respuesta actual del LLM. Si no hay
   acciones, se considera válida (respuesta informativa).
2. Corre `_dryRun.ValidateStrong` sobre esas acciones (reusa el resultado ya conocido si
   es el ciclo 1 sobre la respuesta original y el llamador ya lo pasó como
   `knownFailedDryRun`).
3. Si `dry.Executable`, termina con éxito (`IsValid=true`) y, si esto ocurrió después de
   al menos una corrección real (`cycle > 1`), condensa el error+corrección en una regla
   general y la persiste vía `LearnedErrorsStore.RecordRule` (o `RecordError` si el LLM
   no logró condensarla).
4. Si falla, arma `lastError` con `dry.Errores` y evalúa dos condiciones de corte
   anticipado:
   - **Error idéntico al ciclo anterior** (`sameErrorAsPreviousCycle`): si ya se forzó
     antes el intento de "última chance" (comentar la línea problemática) y el error
     sigue igual, se rinde sin gastar otro ciclo completo.
   - **Estancamiento** (`ActionsEqual`): si la corrección que acaba de traer el LLM es
     IDÉNTICA (por contenido de acciones, no por texto crudo) a la que ya se rechazó, no
     tiene sentido seguir pidiendo lo mismo — se fuerza un único intento final con la
     instrucción de "comentar en vez de reescribir" y se corta, sin agotar los ciclos
     restantes.
5. Si ninguna de esas condiciones aplica, llama a `AskLlmToCorrect`: arma un prompt con
   el rule-set del tipo de objeto (`RuleSets`, diccionario data — no clases de experto
   dedicadas, según diseño explícito del plan), el bloque de RAG/skill universal + del
   tipo (`BuildKnowledgeBlock`, tope `KnowledgeCharCap = 4000` caracteres por bloque), el
   contexto acotado del objeto en foco + relaciones de 1er nivel (`BuildKbMemoryBlock`,
   vía `IKbMemoryAccessor`), el error real de GeneXus y la respuesta a corregir. En el
   último ciclo (o si se fuerza early), agrega la instrucción de "última chance":
   comentar la línea que no se puede arreglar en vez de perder la funcionalidad en
   silencio.
6. Al agotar `MaxCycles` (o cortar antes por las condiciones de arriba), corre una
   validación final sobre `current` — si el intento de "comentar" alcanzó para que el
   resto del plan valide, se considera éxito igual.
7. Si nunca validó, devuelve `IsValid=false` con el último error.

`CancellationToken` se revisa al inicio de cada ciclo (para que el botón "Detener" del
usuario corte entre ciclos, no solo dentro de una llamada al LLM en curso) y se propaga
tal cual (no como error de corrección) si el usuario cancela.

Observabilidad obligatoria: cada resultado (éxito o fallo) se loguea con
`{ objectType, cyclesUsed, success, gxError, ruleSet }` (`LogObservability`).

## Reglas no negociables / límites duros encontrados en el código

- `MaxCycles = 5` (interno, nunca visible al LLM) — antes era 3; se subió para dar más
  oportunidades de que el modelo aprenda del error real de GeneXus dentro de la misma
  conversación.
- `KnowledgeCharCap = 4000` caracteres por bloque de RAG/skill inyectado al corrector,
  para no inflar el prompt.
- El corte por estancamiento/error repetido siempre prioriza UN intento final de
  "comentar la línea problemática" antes de rendirse — nunca se abandona sin intentar
  esa última chance, salvo que ya se haya intentado en el ciclo anterior.
- Las dependencias reales comprometidas anticipadamente (`RealDependencyCommit`) se
  revierten completas si cualquier otro grupo del plan falla — el plan es todo o nada,
  nunca queda un cambio real a medias en la KB.
- El mecanismo de dependencia real está deliberadamente acotado a
  `add_transaction_attribute` y `update_object_property` sobre objetos YA EXISTENTES
  (tools idempotentes) — nunca se extiende a `create_object` ni a `add_variable` (no
  idempotente) ni a niveles/SDT sobre objetos existentes (sin tool de reversión), para
  no arriesgar el flujo de aprobación del usuario.
- Prefijo de temporal `GxBTmp_` (7 caracteres) es una constante compartida por contrato
  con `KbToolBase.DryRunTempPrefix` en `nexus` (le resta ese largo al límite de nombre
  que le informa al modelo) — si cambia, hay que ajustar ambos lados.
- Ningún mensaje de error que llegue al LLM debe contener el nombre interno del
  temporal (`SanitizeTempName` lo garantiza) — verlo confundía al modelo, que lo tomaba
  como objeto real y generaba correcciones imposibles de converger.

## Conexión con `nexus`

`GxBrainCoordinator` (en `Plugins/src/nexus/GxBrain.Nexus.Plugin/GxBrainCoordinator.OpenCode.cs`,
método `StartHttpServer`) instancia ambas piezas:

```csharp
_dryRun = new DryRunEngine(_toolsWrapper);
...
_sentinel = new SentinelSvc(_llmClient, _dryRun,
    new KnowledgeLoader(ComputeKnowledgePath(), gxBrainDir),
    new KbMemoryAccessor(() => _ctxSvc));
```

- `_toolsWrapper` (`IGxToolsWrapper`) le da a `DryRunEngine` acceso a las mismas 70+
  tools MCP que usa el resto del sistema (create_object, add_variable,
  set_part_content, validate_part_syntax, delete_object, etc.) — Sentinel nunca toca el
  SDK Artech directo, solo orquesta tools existentes.
- `_llmClient` (`OpenCodeHttpClient`, en `nexus/.../Mcp/Runner/`) es el `ILlmRunner` que
  `SentinelSvc` usa para pedir la corrección y para condensar reglas aprendidas.
- `KbMemoryAccessor` recibe un `Func<ContextService>` en vez de la instancia directa
  porque `_ctxSvc` (de `cortex`) puede no existir todavía en el momento de construir
  Sentinel (orden de arranque del coordinator) — así siempre usa el `ContextService`
  vigente al momento de cada corrección.

El punto de entrada real es `GxBrainCoordinator.ValidateAndCorrect` (en
`GxBrainCoordinator.UiDispatch.cs`): corre `_dryRun.ValidateStrong` sobre el plan
propuesto por el LLM ANTES de mostrarlo al usuario; si falla, llama a
`_sentinel.Refine(...)` pasándole el `DryRunResult` ya conocido (`knownFailedDryRun`,
evita repetir la misma validación completa) y un `kbLimitsHint`
(`KbToolBase.BuildKbLimitsContextBlock()`) con los límites reales de nombres de la KB
activa. Si Sentinel valida (`refined.IsValid`), el coordinator extrae las acciones y la
explicación corregidas del `CorrectedResponse` y las usa en lugar del plan original; si
Sentinel se rinde, el coordinator devuelve una lista de acciones vacía y anexa a la
explicación el detalle de los errores de GeneXus, para no ofrecerle al usuario un plan
roto para aprobar.
