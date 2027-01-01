# nexus-tools (GxBrain.Nexus.Tools)

Contiene las tools MCP que ejecutan operaciones reales sobre el SDK Artech de GeneXus: leer/crear/modificar objetos de la Knowledge Base. Alrededor de 105 archivos .cs, con 85 tools registradas (79 fijas + 6 condicionales) manualmente en `ToolRegistry`.

## Estructura de carpetas

Fuera de `Tools/`, el proyecto tiene:

- `Context/` (4 archivos): `KbObjectContentReader.cs`, `KbReader.cs`, `UiKbReader.cs`, `UiObjectContentReader.cs` — lectura de contenido de objetos y de UI, usados como soporte por las tools de lectura.
- `Extensions/` (1): `KbObjectExtensions.cs`.
- `Infrastructure/` (1): `GeneXusLocator.cs` — detección de rutas del SDK/IDE instalado.

Dentro de `Tools/Tools/` (namespace `GxBrain.Nexus.Tools.Tools`), 18 subcarpetas por categoría:

| Carpeta | Archivos aprox. | Qué hace |
|---|---|---|
| Base | 1 | Clase base abstracta de toda tool (`KbToolBase`) |
| Crud | 5 | Crear/borrar/renombrar/mover objetos y DataStore |
| Design | 20 (+8 en `Design/Import/`) | Generador de Design System Objects (DSO), catálogo de controles, importador de templates visuales |
| Documentation | 18 | Generación de reportes de KB (diagramas D2, dependencias, layout de forms) |
| Exo | 1 | `AddExternalMethodTool` (External Object) |
| History | 2 | Historial de versiones de objetos GeneXus |
| Ide | 3 | Información de KB/ambiente activo, objetos abiertos |
| Memory | 3 | Búsqueda y estadísticas del historial de sesión (memoria propia de GxBrain, no del SDK) |
| Navigation | 8 | Búsqueda, existencia, tipo, properties y parts disponibles de objetos |
| Patterns | 13 (7 tools + 6 clases de apoyo) | Lectura de instancias de patrones y objetos generados (solo lectura) |
| Parts | 14 | Lectura/escritura de SourcePart, RulesPart, EventsPart, VariablesPart |
| RecycleBin | 3 | Papelera de reciclaje propia de GxBrain (no la de GeneXus) |
| Sdt | 5 | Estructura/items/niveles de SDT, valores de Domain |
| Transaction | 6 | Atributos, niveles, índices de Transaction/BC |
| UiTools | 7 | DataSelector, Menu, Theme, UrlRewrite, UserControl, WebForm |
| Xpz | 8 (incl. 3 helpers no-tool) | Exportar/importar/leer paquetes XPZ |

`Tools/Registry/` contiene `ToolRegistry.cs` y `KbObjectPartRegistry.cs`.

## Patrón base

- **`IKbTool`** (`Plugins\src\shared\GxBrain.Core\Interfaces\IKbTool.cs`): contrato de toda tool. Expone `Name`, `Description`, `Parameters` (JSON Schema vía `ToolParameter`), `ApplicableTypes` (null = todos los tipos), `RequiredPart`, `IsReadOnly`, `RequiresDiffApproval` (default `true` — necesita pasar por el diff panel antes de marcarse como aplicado), `Execute(...)` y `DescribeAction(...)` (texto en lenguaje natural para el usuario, nunca el nombre técnico interno de la tool).

- **`KbToolBase`** (`Tools\Tools\Base\KbToolBase.cs`): implementación base que envuelve `Execute` con try/catch, logging y validación de parámetros requeridos, delegando a un `ExecuteCore` abstracto que cada tool concreta implementa. Provee helpers comunes: `GetString/GetBool/GetInt`, `ValidatePart` (delega en `KbObjectPartRegistry`), `FindObject`, `Params/Required/Optional`, `GetCurrentModel()` (vía `UIServices.KB.CurrentKB.DesignModel`), y validaciones de longitud de nombre/descripción leídas en vivo del modelo activo (p. ej. `SignificantAttributeNameLength`), acotadas a un techo físico de 128 caracteres.

- **`ToolRegistry`** (`Tools\Tools\Registry\ToolRegistry.cs`): registro manual, sin reflexión — el constructor llama a `RegisterAll()`, que hace 85 llamadas explícitas `Register(new XTool())` (79 fijas + 6 condicionales) agrupadas por categoría en comentarios, más `RegisterInternal(...)` para las tools internas (ver más abajo). Expone `Get`, `GetAll`, `GetForObjectType` (filtra por `ApplicableTypes`), `GetForPart`, `Exists`, `IsInternal`, `Count`. Las tools de `RecycleBin` y `Memory` solo se registran si el repositorio/servicio correspondiente fue inyectado al construir el registro (dependen de infraestructura opcional).

- **`KbObjectPartRegistry`** (`Tools\Tools\Registry\KbObjectPartRegistry.cs`): diccionario estático tipo de objeto → conjunto de Parts válidas (`GxPart.Source/Rules/Events/Variables/Table/Index/Form/WebForm/Sdt/ServiceSource/Documentation/EXOStructure/DesignTokens/DesignStyles/DesignElements`). Su método clave, `ValidatePartForType(objectType, part)`, retorna un mensaje de error o `null`, y es la fuente de verdad invocada desde `KbToolBase.ValidatePart`.

## Ejemplos representativos por categoría

- **Parts — `SetPartContentTool`**: reemplaza el contenido completo de una Part (Source, Rules, Events o ServiceGroupSource). Si `obj.Save()` falla, construye un mensaje de error detallado combinando `ValidationException.Output.ErrorText`, el contenido que se intentó guardar y una guía de corrección pensada para que el LLM/Sentinel pueda reintentar.
- **Transaction — `AddTransactionAttributeTool`**: agrega un atributo a una Transaction o Business Component. Si el atributo global no existe, lo crea con el `dataType` indicado; si ya existe en el nivel (caso típico del atributo autogenerado `{Name}Id`), actualiza sus propiedades en vez de fallar — comportamiento idempotente.
- **Navigation — `SearchKbObjectsTool`**: búsqueda de solo lectura por nombre/tipo/descripción parcial sobre `model.Objects.GetAll()`.

Estas tres cubren los patrones típicos del resto de categorías: escritura de contenido crudo (Parts), escritura estructurada e idempotente sobre el modelo (Transaction, Sdt, UiTools), y lectura/búsqueda (Navigation, Ide, History).

## Tools internas (`RegisterInternal`)

`ToolRegistry.RegisterInternal` guarda la tool en un diccionario aparte (`_internalTools`). `Get(name)` y `Exists(name)` la encuentran y `IsInternal(name)` la identifica, pero `GetAll()` y los filtros `GetForObjectType`/`GetForPart` no la incluyen, y `Count` no la cuenta. Los nombres internos se declaran en `InternalToolNames` (`GxBrain.Core\Models`). Una tool interna no aparece en `tools/list`, y el servidor MCP la rechaza en `tools/call` (`McpHttpServer.WriteFlowTools.cs`); solo se invoca por código (`IGxToolsWrapper.Invoke`), por ejemplo desde el DryRun.

### `copy_variables` (interna)

Copia las variables de un objeto real a un temporal de validación del DryRun (`DryRunEngine.SeedVariables.cs`), conservando el tipo completo (SDT, colección, External Object, tipos de usuario) mediante `Variable.Clone`, con `MoveToPart` como respaldo por variable.

| Parámetro | Obligatorio | Descripción |
|---|---|---|
| `sourceObjectName` | Sí | Objeto origen |
| `sourceObjectType` | No | Tipo del objeto origen |
| `targetObjectName` | Sí | Objeto destino; debe empezar con `GxBTmp_` |
| `targetObjectType` | No | Tipo del objeto destino |

- Solo DryRun: un destino sin prefijo `GxBTmp_` se rechaza (`TempObjectNameGuard`), así que nunca modifica objetos reales. El origen no se toca.
- Omite variables estándar/implícitas y las que ya existen en el destino.
- Desmarca `idIsAutoDefinedVariable` en la copia: sin esto GeneXus quitaba las variables auto-definidas al guardar el temporal sin source.
- Hace un único `Save()` al final y relee cada variable; las que GeneXus quitó al guardar se informan en `notCopied`.
- Respuesta: `copiedCount`, `copied`, `notCopied` (`name` + `reason`), `sourceObjectName`, `targetObjectName`.

## `get_variables_part`: campos de tipo

Además de los campos ya existentes, cada variable devuelve: `isCollection`, `typeName` (nombre del tipo personalizado, si lo tiene), `sdtName` (igual a `typeName` cuando el tipo base es SDT; si no, `null`) y `typeModule` (módulo del objeto del tipo).

## Patrones (`Tools\Patterns`, solo lectura)

Tools para leer instancias de patrones de GeneXus (WorkWithPlus por defecto; cualquier patrón instalado: WorkWith, WorkWithDevices, Dashboard...). Todas heredan `KbToolBase`, son `IsReadOnly => true` (hay un test de contrato) y nunca guardan, marcan dirty ni aplican el patrón. Usan `Artech.Packages.Patterns` (paquete NuGet `Artech.Packages.Patterns.Sdk`, referenciado solo desde `GxBrain.Nexus.Tools` en `GxBrain.Artech.props`); no referencian tipos `DVelop.*`.

| Tool | Qué hace |
|---|---|
| `list_pattern_instances` | Instancias del patrón: instancia, padre, tipo, módulo, versión, fechas de actualización/generación. Filtros `parentType`, `nameContains`, `maxResults`; `includeCounts` cuenta objetos generados. |
| `get_pattern_instance` | Contenido de la instancia de un objeto (`objectName` = padre o nombre de la instancia). `format=tree` (default): árbol normalizado con `path`, `maxDepth` (6), `maxNodes` (400), `truncated`; `format=xml`: XML crudo recortado a `maxChars` (60000). |
| `get_generated_objects_for_instance` | Objetos que el patrón generó del padre. Por objeto: nombre, tipo, módulo, rol y `readableParts` (cada Part con la tool que la lee: `get_source_part`, `get_events_part`, `get_variables_part`, `get_form_layout`...). |
| `get_instance_for_generated_object` | Si un objeto es generado por un patrón: patrón, instancia, padre, rol, Parts legibles y `warning` de objeto generado. Si no: `isPatternObject:false`. |
| `get_pattern_definition` | Definición del patrón: versión, tipos padre permitidos, objetos que genera (id/rol, tipo, plantilla de nombre), archivos. |
| `get_wwp_settings` | Configuración general del patrón en la KB: lista de secciones o contenido de una (`section`). |
| `find_wwp_usage` | Busca un nombre como palabra completa en el XML de todas las instancias (`PatternUsageFinder`, sin SDK), con tope de resultados y de tiempo. |

Clases de apoyo: `PatternAccess` (único punto que habla con el SDK: resolver definición vía `PatternEngine.Patterns`, abrir instancia con `PatternInstance.Get(parent, id)` / `GetInstances(model, def, SkipUpdate)`, XML con `PatternInstancePart.ToXmlDocument()`), `PatternXmlTree` (XML a árbol DTO con límites; sin SDK, testeable sin IDE), `PatternSettingsNaming` (plantillas reales desde el XML de settings; sin SDK), `PatternRoleMatcher` (rol por plantilla: settings primero, definición después; sin SDK) y `GeneratedObjectInfo` (Parts legibles por objeto generado).

Notas de diseño:
- El rol de un objeto generado se deduce primero con las plantillas de nombre REALES de los settings del patrón en la KB (`PatternSettings.Get(model, def)` + `PatternPart.ToXmlDocument()`, sección `Objects`, atributos `Selection`, `View`, `DataSelector`, `TitleFilterServiceProc`, `Export*`... con marcador `<Object>`; un atributo ausente usa el `DefaultValue` del esquema `WorkWithPlusSettings.xml`) y, si no coincide, con la plantilla de la definición (`WW{Parent.Name}`). `roleSource` = `settings` o `heuristic:name-template`; `roleTemplate` indica la plantilla usada. `InstanceObjects` no tiene constructor público, así que no se puede leer el rol real ni el `originPath`. Se devuelven `roleCandidates` cuando varias plantillas coinciden. Log `[Patterns][Rol]` por objeto.
- Las instancias se abren con `OpenOptions.SkipUpdate` en el listado; los logs `[Patterns][H1..H4]` registran qué funcionó y si `Dirty` cambió, para cerrar las hipótesis del plan (`doc/plan-gxtools-wwplus.md`).
- Tests: `PatternXmlTreeTests` (normalizador y roles, sin IDE) y `PatternToolsContractTests` (toda tool de `Tools\Patterns` es `IsReadOnly`).

## Tests (`GxBrain.Nexus.Tools.Test`)

Archivos relevantes: `Design/*` (ControlCatalog, DesignCatalog, DesignDocRenderer, DesignManifest, DesignPaths, DesignTokenSet), `Mcp/` (ChatEngineGuard, OpencodeAuth, PhaseOrchestrator, `WritePipelineTests`), `Memory/DatabaseInitializerTests`, y en `Tests/` (`KbObjectPartRegistryTests`, `KbToolBaseParameterValidationTests`, `ToolRegistryMetadataTests`).

- **`ToolRegistryMetadataTests`**: valida que el registro tenga al menos 42 tools, con nombres únicos y `Description`/`Parameters` no nulos; mantiene una lista explícita de ~42 nombres de tool que deben existir; verifica `GetForObjectType` para Procedure/Transaction/SDT; confirma que las tools de escritura (`create_object`, `set_part_content`, etc.) tengan `IsReadOnly=false` y las de lectura `IsReadOnly=true`. Usa `GxTestEnvironment.IsAvailable` para marcarse como Inconclusive si GeneXus no está instalado en la máquina.
- **`WritePipelineTests`**: aunque vive en este proyecto, testea el pipeline de `sentinel`/`ExecutionEngine`/`DryRunEngine`, no las tools en sí. Valida que el DryRun lea el resultado real de `validate_part_syntax` (no solo si corrió sin excepción), que pase `pendingVariables` del plan al validador, que Sentinel inyecte el RAG/skill real correspondiente al tipo de objeto al corregir, y que `ExecutionEngine` revierta (`remove_variable`) una variable agregada si una acción posterior del mismo plan falla — todo con fakes de `IGxToolsWrapper`/`ILlmRunner`/`IKnowledgeLoader`.

Estas suites indican que lo considerado crítico en este componente es: la integridad de los metadatos del registro de tools (que el LLM siempre tenga una lista consistente y correcta de tools disponibles) y la corrección del pipeline de escritura con rollback real ante fallos parciales.

## Validación de parts por tipo de objeto

`KbObjectPartRegistry.ValidatePartForType(objectType, part)` es la fuente de verdad única, invocada desde `KbToolBase.ValidatePart` y usada explícitamente en `SetPartContentTool` (valida temprano si el tipo de objeto ya se conoce, y de nuevo tarde si el tipo se autodetecta recién al encontrar el objeto).
