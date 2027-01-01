# Plan: GxTools de solo lectura para WorkWithPlus (WW+)

Fecha: 2026-12-21. Alcance: PLAN, sin código. Leyenda: **[V]** verificado (reflexión sobre DLL o lectura de archivo instalado); **[H]** hipótesis (no verificada, requiere KB real o prueba en IDE).

Método de verificación: reflexión solo-lectura con `Assembly.LoadFrom` + `AssemblyResolve` hacia `C:\GeneXus\18` y `C:\GeneXus\18\Packages` (script en `V3.1\tmp\refl.ps1`) y lectura de los XML de definición. **No se abrió ninguna KB**: todo lo que dependa de datos reales queda como [H].

---

## 1. Estado actual (qué hay hoy)

- **[V]** No existe ninguna tool que lea patrones. Búsqueda de `Pattern|WorkWith|WWP` en `Plugins\src\nexus\GxBrain.Nexus.Tools\Tools`:
  - `Registry\KbObjectPartRegistry.cs:77-78`: registra un tipo `"WorkWith"` con Parts Events/Rules/Variables/WebForm. Corresponde al patrón **WorkWith for Web nativo** (no WW+), y por el nombre no sirve para WW+: WW+ no es un tipo de objeto, es una *instancia de patrón* colgada de otro objeto.
  - `Crud\CreateObjectTool.cs:108`: lista `WorkWith` como "No disponible" para crear.
  - `UiTools\SetWebFormContentTool.cs:16`: aplica a WebPanel/WorkWith/Panel/MasterPage (escribe WebForm; no toca instancias de patrón).
  - `Design\ControlCatalog.cs`, `Design\DesignSystemSource.cs`: usan `PATTERN_ELEMENT_CUSTOM_PROPERTIES` en el XML del WebForm (propiedad de controles dentro de un WebPanel, **no** la instancia del patrón). Citan "WWP DynamicForms.xml" como fuente de ejemplos.
  - `Documentation\GenerateKbDocumentationTool.cs:704-724`: `DetectPatterns` detecta "WorkWithPlus" **por nombre de módulo** (heurística de texto), no por instancias.
- **[V]** `Plugins\knowledge\rag\genexus-workwith-rag.md` y `skill\genexus-workwith.md` describen un DSL `WorkWith Cliente / List / Grid / Detail` que **no corresponde** al XML real de WW+ (ver §2). Riesgo: el LLM recibe sintaxis inventada. Se propone reemplazarlos (Fase 6).
- **[V]** `ObjectDetector.cs` (Cortex) detecta objetos por nombre contra el inventario; no conoce patrones. `IKbReader` (cortex) devuelve solo `KbObjectInfo` (tipo, módulo, referencias): sin noción de "generado por patrón".
- **[V]** `AgentWritePolicy` clasifica por `tools.IsWriteTool(name)`: toda tool con `IsReadOnly => true` (default de `KbToolBase`) se lista a los agentes sin cambios (`IsListedForAgent`, rama `kind == Read`). No requiere tocar la política para tools de lectura nuevas.

## 2. WW+ en esta máquina y cómo se representa en el SDK

### 2.1 Instalación [V]
- Ruta: `C:\GeneXus\18\Packages\Patterns\WorkWithPlus\`
- Implementación: `DVelop.Patterns.WorkWithPlus.dll` (30 MB), versión de archivo **16.0.6.7713**; `WorkWithPlus.Pattern` declara `Version="16.0.6"`, `Id="07135890-56fc-489b-b408-063722fa9f7d"`, `Publisher="WorkWithPlus"`.
- Definición: `WorkWithPlus.Pattern` (objetos generados), `WorkWithPlusInstance.xml` (esquema de la instancia, 706 KB), `WorkWithPlusSettings.xml` (esquema de settings, 609 KB), `WorkWithCustomTypes.xml`, `Resources\*.xml` (plantillas base: `BaseDesignSystem.xml`, `BaseXmlMasterPage.xml`, `BaseXmlObjects.xml`, `AIObjects.xml`, ...).
- Padres permitidos (`<ParentObjects>`): **Transaction, WebPanel, Procedure, SDPanel**. `InstanceName = "WorkWithPlus{0}"`.
- También presentes: `Packages\Patterns\WorkWith\Artech.Patterns.WorkWith.dll` (WorkWith nativo) y `WorkWithDevices`; `Libraries\WorkWithPlus*` (runtime, no relevante para lectura).
- **[H]** Que la KB del usuario tenga el patrón aplicado y settings cargados (no se abrió KB). La versión instalada puede diferir de la versión con que se aplicó la instancia (el esquema tiene `Version` y `IPatternVersionAdapter`).

### 2.2 Modelo en el SDK [V, salvo indicación]
`Artech.Packages.Patterns.dll` (`C:\GeneXus\18\Packages\`, 241 tipos):

| Concepto | Tipo / miembro (evidencia) |
|---|---|
| Instancia del patrón | `Artech.Packages.Patterns.Objects.PatternInstance : PatternBase : KBObject`. Es un **KBObject propio** (atributo `KBObjectComposition` con Parts `PatternInstancePart` + `DocumentationPart`). Props: `KBObjectKey` (EntityKey del objeto padre), `KBObject` (padre), `Definition`, `PatternPart`, `GeneratedObjects` (`IEnumerable<KBObject>`), `LastInstanceUpdate/Generation/CalculateDefault` (`TimestampData`), `GetFullName()` |
| Obtener instancia | `PatternInstance.Get(KBObject parent, Guid patternId)` ; `Get(KBModel, Guid, int)`; `Get(KBModel, Guid, QualifiedName)`; `GetAll(KBModel)`; `GetInstances(KBModel, PatternDefinition[, OpenOptions])`; `GetInstancesKeys(KBModel, PatternDefinition)` (barato: solo `EntityKey`) |
| Objeto generado → instancia | `InstanceManager` (clase estática, `Artech.Packages.Patterns.Engine`): `GetInstance(KBObject)`, `IsInstanceObject(KBObject, out PatternDefinition)`, `IsObjectDefault(PatternInstance, KBObject)`. También `IPatternObject.GetPatternInstanceEx()/GetPatternElement(string)/GetKBObject()` [**H**: ningún tipo de `Artech.Genexus.Common` lo implementa según reflexión; probablemente lo implementan los tipos dinámicos del paquete — no confirmado] |
| Instancia → objetos generados | `PatternInstance.GeneratedObjects`; `InstanceObjects.Objects` → `InstanceObject { Object (PatternObject), Element, GeneratedObject, Generate, Name, Guid, Type }` y `InstanceObjects.Groups` / `GetGroup(string id)` |
| Archivos generados | `InstanceFiles/InstanceFile { File, Element, Name, Output, Encoding }` |
| Definición del patrón | `Definition.PatternDefinition`: `Id, Name, Version, Publisher, Objects (PatternObject[]), Files, ParentTypes, InstanceSpecification, SettingsSpecification, SettingsName`. `Definition.PatternObject`: define cada objeto generado (`Id`, `Type`, `Name` plantilla, `Element` XPath) |
| Parts | `PatternPartType.Instance = a51ced48-7bee-0001-ab12-04e9e32123d1`, `Settings = 3c89746e-54b1-441a-8f3f-97cc81be06bd`, `Virtual = d8074ef1-17d8-0000-0002-b49c0f0c02f3` |
| Árbol de la instancia | `PatternInstancePart : PatternBasePart`: `RootElement` (`PatternInstanceElement`), `SelectElements(xpath)`, `SelectSingleElement(xpath)`, `CreateNavigator()` (XPath), `ToXmlDocument()` / `ToXmlDocument(IPatternCustomSerialization)` |
| Nodo | `PatternInstanceElement`: `Name, Type, TypeName, Caption, Path, Parent, Children (PatternInstanceElementChildren), Attributes (PatternInstanceElementAttributes: PropertiesObject), Specification, ToXmlString(), SelectElements(string)` |
| Settings globales | `PatternSettings : PatternBase` (KBObject), `PatternSettings.Get(KBModel, PatternDefinition)`; Part `PatternSettingsPart` (hereda `PatternBasePart` → mismo recorrido XML) |
| Serialización JSON | `Engine.InstanceToJson.ToJson(PatternBase, IPatternCustomSerialization)` y `GetDependencies(...)` (¡existe JSON nativo!) |
| Motor | `PatternEngine` (público, no estático): `Patterns`, `GetPatternDefinition(Guid|string)`, `GetPatternDefinitionBySettingsGuid`. Lo instancia `Package` (`IGxPackage`) en `Initialize(IGxServiceProvider)` |

**Hipótesis abiertas sobre el modelo [H]:**
1. Cómo obtener la instancia de `PatternEngine` desde el plugin (no hay miembro estático que lo devuelva; probable servicio del `IGxServiceProvider`/`CommonServices`). Alternativa que **no requiere el motor**: `PatternInstance.Definition` (por instancia) y `PatternInstance.GetAll(model)` filtrado por `Definition.Id == 07135890-56fc-489b-b408-063722fa9f7d`. Verificar en IDE antes de fijar el diseño.
2. Si `model.Objects.GetAll()` incluye los `PatternInstance` como objetos (tipo propio por patrón, `Package.GetKBObjectDescriptors`) o solo se llega por `PatternInstance.Get(parent, id)`. Condiciona el costo de `list_pattern_instances`.
3. `GeneratedObjects` puede incluir objetos aún no generados/guardados (`SaveObject` es `bool?`); decidir si se filtran los `Generate == false`.
4. Que `PatternInstance.Get` abra el objeto en modo lectura sin marcarlo dirty/lockearlo (`OpenOptions`): hay que fijar una `OpenOptions` de solo lectura. Verificar que no dispare `ApplyPattern`.

### 2.3 Estructura del esquema de la instancia WW+ (de `WorkWithPlusInstance.xml`) [V]
- Raíz `instance` (tipo `Instance`; atributos: `updateTransaction, webUserExperience, baseWebForm, afterInsert, afterUpdate, afterDelete, EnableAuditing, AuditingCondition, multiTenantSupport, ...`), hijos: `transaction, level, WPRoot, PRRoot, GXTest`.
- `instance@type`: `"WebPanel"` vs resto (`Transaction`, `Procedure`, `SDPanel`) — usado en los XPath del `.Pattern`.
- `level` → hijos: `descriptionAttribute, selection, extraSelection, prompt, promptMultiple, view, extraView, association, associationSelection`.
- `selection` (atributos incluyen `GenerateDataSelectorForConditions, detailRedirection, IsSplitScreenWithTabs, AllTenantsView, ...`; hijos `AI, parameters, conditions, hierarchySettings`; los **orders, filtros, grid, atributos y acciones** viven en los elementos tipo `SelectionGeneral/GridTable/Orders/GridAttribute/UserAction/StandardAction`).
- `view` → `ViewTable` (+ `tabs`: `tabularTab`, `gridTab`).
- `WPRoot` (WebPanel con patrón): tablas libres (`FreeStyleTable`), `WPTable`, acciones, `events`.
- Tipos de elemento relevantes: `Attribute/GridAttribute/TrnTableAttribute/FilterAttribute*`, `UserAction/UserActionGrid/StandardAction*`, `Order/Orders/OrderAttribute`, `Condition/Conditions`, `Parameter/Parameters`, `Link/Popover`, `Association*`, `EventsBlocks`, `GXTest`.
- Los nombres de elemento **son datos del esquema** (no hay que codificarlos): se leen de `PatternBasePart.Specification` / `PatternInstanceElement.Specification` en runtime.

### 2.4 Objetos generados (de `WorkWithPlus.Pattern`, `<Objects>`) [V]
Convención de nombres (plantilla → objeto):
| Id | Tipo | Nombre | Origen XPath |
|---|---|---|---|
| Selection | WebPanel | `WW{Parent}` | `instance/level/selection` |
| View | WebPanel | `View{Parent}` | `level/view` (WebPanel) |
| Prompt | WebPanel | `Prompt{Parent}{name}` | `level/prompt` |
| ExtraSelection / ExtraView / AssociationSelection / Association | WebPanel | `ExtraWW…`, `ExtraView…`, `AssociationWW…`, `Association…` | `extraSelection/…` |
| TabTabular / TabGrid | WebComponent | `{wcname}` | `…/tabs/tabularTab|gridTab` |
| Export*/Import*/CalculateGroupTotalizers* | Procedure | `ExportWW{P}`, `ExportReport{P}`, `ExportCSV{P}`, `CalculateGrpTot{P}` ... | selection/extraSelection/gridTab |
| GridSDT / ExtraGridSDT / TabGridSDT / WPGridSDT / WizardData | SDT | `WW{P}SDT`, ... | |
| *DataSelector | DataSelector | `WW{P}DS` (si `GenerateDataSelectorForConditions="True"`) | |
| *TitleFilterProc | Procedure | `GetWW{P}FilterData` ... | |
| GridDataService/Count/RPC | Procedure | `WW{P}Data`, `WW{P}Count`, `WW{P}RPC` | |
| TransactionData | WebPanel | `{P}Data` | `instance/transaction` |
| PanelView/PanelPrompt/PanelTab*/PanelTransactionData | SDPanel | `{P}View`, `{P}Prompt`, ... | para `@type != WebPanel` |
| APIObject | API | `{P}API` | |
| LoadAudit / LoadDVCombo / AIData / AIGridData / LoadDynamicSectionData | Procedure | varios | |
| WizardStep / ListView | WebComponent | `{P}{Name}` | |

→ La relación nombre⇄generado **no se debe inferir por nombre** (frágil): usar `InstanceManager.GetInstance` / `GeneratedObjects` ([V] firma; [H] comportamiento) y dejar el patrón de nombres solo como heurística de respaldo.

### 2.5 Settings, Master Pages, Design System, Templates [V]
`WorkWithPlusSettings.xml` raíz `Config` con hijos: `Template, Template_an, NMObjects, Objects, Theme(_nm/_an), Labels, Grid, MasterPages, StandardFilters, ...`. `Config.Objects` define por tipo (View, Selection, Prompt, Export, ImportExcel, ...) las opciones de generación; `MasterPages` define master por rol (Selection, Transaction, View, Prompt); `Theme` y `Resources\BaseDesignSystem*.xml` definen el Design System; `InstanceTemplates/WPInstanceTemplates/RPTemplates` definen plantillas (`TabTransaction/TabGrid/...`). **[H]** Contenido real de esta KB (qué master pages/templates tiene configurados) — requiere KB abierta.
Los **objetos de Master Page / Theme / DesignSystem de DVelop** que importa el patrón (`ResourcesToImportThemeUpdates`, etc.) son objetos normales de la KB (MasterPage, Theme, DesignSystem) → ya los cubren `list_objects_by_type`, `get_part_content`; falta solo identificar cuáles son "de WW+" (ver `get_wwp_settings`).

---

## 3. Diseño propuesto de tools (todas `KbToolBase`, `IsReadOnly => true`, carpeta `Tools\Patterns\`, namespace `GxBrain.Nexus.Tools.Tools.Patterns`)

Convenciones comunes: sin estado estático mutable; todo `catch` con `Log.Error/Warn`; `session` por parámetro; modelo vía `GetCurrentModel()`; límites de tamaño (`maxNodes`, `maxChars`) con indicador `truncated`; errores como `ToolResult.Fail` con mensaje accionable ("WW+ no instalado", "el objeto X no tiene instancia WW+"). Los JSON de salida son ejemplos ilustrativos (nombres de campo de contrato propuesto; valores de ejemplo, no leídos de una KB).

Clase auxiliar común (no tool): `PatternAccess` (una responsabilidad: abrir instancia/settings/definición en modo lectura, detectar WW+ por `Definition.Id`, normalizar `PatternInstanceElement` → árbol DTO). Tests unitarios sobre el normalizador usando XML (ver §5).

### 3.1 `list_pattern_instances`
- Parámetros: `patternName` (string, default `"WorkWithPlus"`; acepta cualquier patrón instalado), `parentType` (opcional: Transaction/WebPanel/Procedure/SDPanel), `nameContains` (opcional), `maxResults` (int, 200).
- Salida:
```json
{ "pattern": "WorkWithPlus", "patternVersion": "16.0.6", "count": 2, "instances": [
  { "instanceName": "WorkWithPlusCliente", "parent": "Cliente", "parentType": "Transaction", "module": "Ventas",
    "lastUpdate": "2026-12-01T10:22:00", "lastGeneration": "2026-12-01T10:25:10",
    "generatedCount": 28 } ] }
```
- API: `PatternInstance.GetInstancesKeys` + `GetInstances(model, def)`; `GeneratedObjects.Count()` opcional (`includeCounts`, default false por performance).

### 3.2 `get_pattern_instance`
- Parámetros: `objectName` (padre **o** nombre de instancia), `objectType` (opcional), `patternName` (default WW+), `format` (`tree` | `xml`, default `tree`), `path` (opcional: sub-árbol, p.ej. `level/selection`), `maxDepth` (int, 6), `maxNodes` (int, 400), `includeDefaults` (bool, false: omite atributos iguales al valor por defecto del esquema).
- Salida `tree`:
```json
{ "instance": "WorkWithPlusCliente", "parent": "Cliente", "path": "instance/level/selection",
  "root": { "type": "Selection", "name": "", "attributes": {"detailRedirection": "..."},
    "children": [
      { "type": "Orders", "children": [ { "type": "Order", "name": "ClienteNombre", "attributes": {}, "children":[ {"type":"OrderAttribute","name":"ClienteNombre"} ] } ] },
      { "type": "GridTable", "children": [ { "type": "GridAttribute", "name": "ClienteEmail", "attributes": {"width":"200"} } ] } ] },
  "nodeCount": 37, "truncated": false }
```
`format=xml` devuelve `PatternInstancePart.ToXmlDocument()` (tal cual, recortado a `maxChars`).
- API: `PatternInstance.Get(parent, definitionId)` → `PatternPart.RootElement` / `SelectSingleElement(path)`; recorrido `Children`/`Attributes` (**[H]** cómo enumerar `PatternInstanceElementAttributes` — es un `PropertiesObject`; alternativa segura y ya verificada: `PatternInstanceElement.ToXmlString()` y parsear a árbol DTO, o `InstanceToJson.ToJson`). Decisión: implementar sobre **XML** (`ToXmlString`) para no depender de enumeración de propiedades; luego comparar con `InstanceToJson` en Fase 1.

### 3.3 `get_wwp_settings`
- Parámetros: `section` (opcional: `Objects|MasterPages|Theme|Labels|Grid|StandardFilters|Templates|Security|...` o XPath bajo `Config`), `format` (`tree|xml`), `maxNodes`.
- Salida: árbol normalizado como 3.2 + resumen: `{ "patternVersion":"16.0.6", "masterPages":{"Selection":"WWPMasterPage",...}, "designSystem":"...", "templates":[...] }`.
- API: `PatternSettings.Get(model, def)` → `PatternPart.RootElement`. **[H]** que el settings exista (puede no estar creado si WW+ nunca se aplicó) → responder "sin settings" sin fallar.

### 3.4 `get_generated_objects_for_instance`
- Parámetros: `objectName` (padre), `patternName`, `includeType` (opcional filtro), `includeOrigin` (bool, true: elemento de la instancia que lo origina).
- Salida:
```json
{ "instance": "WorkWithPlusCliente", "count": 28, "objects": [
  { "name": "WWCliente", "type": "WebPanel", "role": "Selection", "originPath": "instance/level/selection", "generate": true },
  { "name": "ViewCliente", "type": "WebPanel", "role": "View", "originPath": "instance/level/view" },
  { "name": "ExportWWCliente", "type": "Procedure", "role": "ExportSelection" } ] }
```
- API: `InstanceObjects.Objects` (`InstanceObject.Object.Id` = rol, `.Element.Path`, `.GeneratedObject`) — **[H]** cómo construir `InstanceObjects` desde el plugin (clase pública; origen probable `PatternInstance`/motor, no confirmado); respaldo: `PatternInstance.GeneratedObjects` + `InstanceManager.IsInstanceObject` + rol por patrón de nombre del `.Pattern`.

### 3.5 `get_instance_for_generated_object`
- Parámetros: `objectName`, `objectType` (opcional).
- Salida: `{ "isPatternObject": true, "pattern": "WorkWithPlus", "role": "Selection", "instance": "WorkWithPlusCliente", "parent": "Cliente", "originPath": "instance/level/selection", "warning": "Objeto generado: los cambios se pierden al re-aplicar el patrón; editar la instancia o los eventos/reglas permitidos por el patrón." }`; si no: `{ "isPatternObject": false }`.
- API: `InstanceManager.IsInstanceObject(obj, out def)` + `InstanceManager.GetInstance(obj)`. Es la tool más valiosa para el chat/agentes (evita editar un `WWCliente` generado).

### 3.6 `find_wwp_usage`
- Parámetros: `kind` (`attribute|variable|action|procedure|condition|any`), `name` (string), `section` (opcional: `selection|view|transaction|prompt|filters|orders`), `maxResults`.
- Salida: `{ "name":"ClienteEmail", "count":3, "matches":[ {"instance":"WorkWithPlusCliente","path":"instance/level/selection/…/GridAttribute[@name='ClienteEmail']","elementType":"GridAttribute","context":"Grid (columna)"} ] }`.
- Implementación: barrido de instancias WW+ (3.1) con `SelectElements(xpath)`; búsqueda por XPath genérico (`.//*[@attribute='X' or @name='X']`) sobre el XML de la instancia — evita codificar nombres de elementos. Complementa `find_attribute_usage` (que no ve las instancias). **[H]** performance en KB grande (ver riesgos): cachear por (`LastInstanceUpdate`) dentro de la propia llamada (sin estado global).

### 3.7 Tools adicionales que la investigación justifica
- `get_pattern_definition` — `{pattern, version, parentTypes, objects:[{id,type,namePattern,elementXPath}]}` desde `PatternDefinition.Objects/Files/ParentTypes`. Justificación: el LLM necesita el contrato de nombres/roles sin depender de docs estáticas. (Fuente verificada.)
- `get_pattern_element_schema` — para un tipo de elemento (`Selection`, `GridAttribute`, ...) devuelve atributos, tipo, enum, defaults y hijos permitidos desde `SpecificationType` (`Specification.*`). Justificación: el esquema pesa 700 KB; el LLM no puede leerlo entero, pero sí consultar un tipo. Prepara futuras tools de escritura (fuera de alcance).
- `list_installed_patterns` — `PatternEngine.Patterns` (**[H]** acceso al motor) o enumeración de `Packages\Patterns\*\*.Pattern`; permite que 3.1 acepte `patternName` y que `detect` sepa si WW+ está disponible. Mínimo viable: reportar solo WW+/WorkWith/WorkWithDevices si falla el motor.
- (No incluir ahora) lectura de Design System/Master Pages DVelop: ya cubierta por tools de objetos + `get_wwp_settings`.

### 3.8 Cambios a registros y contratos
- `Registry\ToolRegistry.cs`: nuevo bloque `// Patrones (WW+)` con `Register(new ListPatternInstancesTool())`, … y `using GxBrain.Nexus.Tools.Tools.Patterns;`. Actualizar el contador/CLAUDE.md ("47 tools" → 47 + N) y la documentación de tools (`V3\AGENTS.md`).
- `Registry\KbObjectPartRegistry.cs`: **no se agrega** un tipo "WorkWithPlus" (no es tipo de objeto). Se propone **solo** una constante nueva `GxPart.PatternInstance = "PatternInstancePart"` y `GxPart.PatternSettings = "PatternSettingsPart"` para validación de `get_part_content`/`get_available_parts` **[H: decisión de diseño — evaluar si basta con las tools nuevas y no tocar el registro]**. Revisar además el tipo `"WorkWith"` existente (patrón nativo): mantenerlo, pero documentar que **no** es WW+. Test: `KbObjectPartRegistryTests` espera ≥33 tipos; no cambia.
- `ToolTester` / `TestData\GxTestObjects.cs` (Plugin): añadir casos para las tools nuevas (el probador existente ya referencia "WorkWith").
- **Cortex / contexto (Fase 5):**
  - `IKbReader` (contrato en cortex) + `KbReader`/`UiKbReader` (nexus): extender `KbObjectInfo` con `PatternInfo` opcional (`pattern`, `role`, `instanceName`, `parent`) calculada con `get_instance_for_generated_object` en lote **(H: costo)**; así `KbSemanticChunker`/mapa de KB marcan "WWCliente → generado por WW+ (Selection de Cliente)".
  - `ContextService.BuildPromptContext` / pipeline de pre-fetch: cuando el objeto detectado es generado por WW+ → incluir resumen de la instancia (`get_pattern_instance` con `path` acotado al rol: `selection` para `WW*`, `view` para `View*`) + advertencia "no editar el objeto generado". Cuando el objeto detectado es un **padre con instancia WW+** → incluir índice de la instancia (roles + objetos generados) pero no el árbol completo. Presupuesto: ≤ 8 KB por instancia (límite global existente 100 KB).
  - `knowledge\`: reemplazar `rag\genexus-workwith-rag.md` y `skill\genexus-workwith.md` por contenido real (instancia WW+ XML, roles de objetos generados, regla "no editar generados"); regenerar `knowledge_catalog.json`. Distinguir WorkWith nativo vs WW+.
  - `GenerateKbDocumentationTool.DetectPatterns`: reemplazar la heurística por nombre de módulo con `list_pattern_instances` (conteo real de instancias WW+) **[opcional, Fase 6]**.
- **`Agents\AgentWritePolicy.cs`: sin cambios funcionales.** Todas las tools nuevas son `IsReadOnly => true` → `Classify` las trata como `Read` y `IsListedForAgent` las lista siempre. Acciones:
  1. Test en `AgentWritePolicyTests`: cada tool nueva clasificada como `Read` y **ausente** de `AllowedWriteTools`.
  2. Test de contrato de registro: toda tool de `Tools\Patterns\` debe tener `IsReadOnly == true` (evita que una futura tool de escritura de instancias quede abierta por error). Cualquier futura escritura de instancias WW+ requerirá decisión explícita (hoy `set_part_content` sobre WebForm/eventos de objetos generados ya puede ser pisado al re-aplicar el patrón).
  3. Actualizar el comentario de cabecera si se mantiene la lista de "excluidas por diseño".

---

## 4. Fases de implementación (cada una construible y validable)

| Fase | Contenido | Validación |
|---|---|---|
| **0. Spike en IDE** (sin entregable de producción) | Script/tool temporal de diagnóstico dentro del plugin (o reflexión) que, con una KB real: obtiene el motor/definición WW+, lista instancias, abre una, recorre `RootElement`, lee `GeneratedObjects`, `InstanceManager.GetInstance`, `PatternSettings.Get`. Resuelve las [H] de §2.2 | Resultados anotados en este documento; **gate**: si `PatternInstance.Get` marca dirty/bloquea o dispara `ApplyPattern`, rediseñar apertura (`OpenOptions`) |
| **1. Núcleo + `list_pattern_instances` + `get_pattern_instance`** | `PatternAccess`, normalizador XML→árbol DTO, límites/truncado, detección WW+ por `Definition.Id` | Build `Build-GxBrain.ps1`; tests unitarios del normalizador; prueba manual en KB real |
| **2. Relación instancia↔generados** | `get_generated_objects_for_instance`, `get_instance_for_generated_object`, `get_pattern_definition` | Test con KB real: `WWCliente` ⇄ `Cliente` ; objeto no generado → `isPatternObject:false` |
| **3. Settings** | `get_wwp_settings`, `get_pattern_element_schema` | KB con/sin settings; secciones `MasterPages`, `Objects` |
| **4. Búsqueda** | `find_wwp_usage` (+ `list_installed_patterns`) | Comparar con `find_attribute_usage`; medir tiempo en KB grande |
| **5. Contexto/RAG (Cortex)** | `KbObjectInfo.PatternInfo`, enriquecimiento en `ContextService`/pre-fetch, advertencia de objeto generado, presupuesto de tamaño | Tests de `ContextService` con `FakeKbReader` (sin IDE); verificar dump `gxbrain_kb_context.md` en KB real |
| **6. Conocimiento y política** | Reescritura de `knowledge\*workwith*`, catálogo, tests de política de agentes, `DetectPatterns` real, AGENTS.md/CLAUDE.md | `KnowledgeCatalog` tests; `AgentWritePolicyTests` |

Cada fase se despacha como instancia nueva de `equipo-coordinador`, pasando `DECISIONES.md` y la sección de fase (regla del usuario).

## 5. Pruebas

**Sin IDE (CI/consola):**
- Normalizador XML→árbol DTO, truncado (`maxNodes`/`maxDepth`), `includeDefaults`, búsqueda por XPath de `find_wwp_usage`: con **fixtures XML** de instancia (extraer un ejemplo mínimo a partir del esquema `WorkWithPlusInstance.xml`; no hay instancia real aún).
- Validación de parámetros (`Required/Optional`), errores ("sin KB activa", "WW+ no instalado").
- Test de contrato de `ToolRegistry`: nombres únicos snake_case, `IsReadOnly` de `Tools\Patterns\*`; `AgentWritePolicyTests`.
- Cortex: `ContextService` con `FakeKbReader` extendido con `PatternInfo`.
- Test de carga de esquemas: parsear `WorkWithPlusInstance.xml/Settings.xml` de `C:\GeneXus\18` si existen (skip si no) para `get_pattern_element_schema`.

**Requieren KB real (IDE):** apertura de instancia (`PatternInstance.Get`), `GeneratedObjects`/`InstanceManager`, `PatternSettings.Get`, versión de WW+ vs. versión de la instancia, performance, ausencia de efectos secundarios (objeto dirty, locks, regeneración). Registrar en el `ToolTester` del plugin con casos sobre una Transaction conocida.

## 6. Riesgos

1. **Versiones de WW+**: instalada 16.0.6.7713; instancias antiguas pueden tener esquema distinto (`IPatternVersionAdapter`). Mitigación: devolver `patternVersion` de la instancia (`PatternBasePart.PatternVersion`) y avisar si difiere; no convertir (la lectura no debe disparar conversión: `ForceConversion=false`) **[H]**.
2. **Efectos secundarios de abrir instancias** (conversión de versión, dirty, lock, `ApplyPattern` automático). Gate de Fase 0.
3. **Acceso al motor/definición** no confirmado (§2.2-1): depende de servicios internos del IDE; posible dependencia de hilo UI (las tools actuales usan `UIServices.KB`, mismo modelo).
4. **Licencias/protección**: WW+ es comercial; `DVelop.Patterns.WorkWithPlus.dll` puede no ser referenciable/redistribuible. Diseño propuesto **solo** referencia `Artech.Packages.Patterns.dll` (parte de GeneXus) y trabaja sobre XML genérico; **no** referenciar tipos `DVelop.*` (versión-dependientes, 2382 tipos). Confirmar con el usuario que la lectura de la instancia es aceptable.
5. **Objetos de patrón no cargados**: si el paquete WW+ no está instalado/cargado en otra máquina, `GetInstances` puede fallar o devolver instancias sin `Definition`. Manejo: detectar y responder "patrón no disponible" sin excepción.
6. **Performance en KB grandes**: `GetInstances` abre cada instancia (XML de cientos de KB). Mitigación: `GetInstancesKeys` para listados, `includeCounts=false`, límites de nodos/caracteres, `find_wwp_usage` con `maxInstances` y timeout; no cachear en estático (regla del proyecto).
7. **Tamaño de salida/contexto**: una instancia WW+ real puede superar 100 KB. Mitigación: sub-árboles por `path`, `includeDefaults=false`, presupuestos en Cortex.
8. **Conocimiento previo inventado** en `knowledge\*workwith*`: ya presente; riesgo de contradecir las tools. Fase 6.
9. **Confusión de nombres**: `WorkWith` (nativo, ya en `KbObjectPartRegistry`) vs WW+. Documentar y nombrar las tools con `pattern`, no `workwith`.
10. **Generados "mutables"**: `set_part_content`/agentes pueden editar `WWCliente` y perder cambios al re-aplicar. Fuera de alcance de este plan (solo lectura), pero la advertencia de `get_instance_for_generated_object` mitiga.

## 7. Preguntas abiertas para el usuario

1. ¿Qué KB uso para el spike de la Fase 0 (nombre de una Transaction con WW+ aplicado, p.ej. con `WWxxx`/`Viewxxx`)? Sin KB real no se pueden cerrar las [H].
2. ¿Las tools deben cubrir solo **WW+ 16.0.x** o cualquier patrón instalado (WorkWith nativo, WorkWithDevices, Dashboard)? El diseño es genérico, pero WW+ es el único con normalización de roles verificada.
3. ¿Se acepta incluir el XML crudo de la instancia en la respuesta (`format=xml`)? Puede contener nombres/condiciones de negocio y ser grande.
4. ¿Prioridad entre contexto automático (Fase 5, impacta cada prompt) y las tools "a pedido" (Fases 1-4)? Propuesta: 1→2→5→3→4→6.
5. ¿Se quiere que `DetectPatterns` de la documentación de KB use las instancias reales (cambia el contenido de informes existentes)?
6. ¿Escritura de instancias WW+ (agregar columna al grid, filtros, acciones) entra en un plan posterior? Este plan la excluye explícitamente; requeriría decidir la política de agentes y el re-apply del patrón.

---

## 8. Estado de implementación Fases 1-2 (2026-12-21)

Implementado en `Tools\Patterns\`: `list_pattern_instances`, `get_pattern_instance`, `get_generated_objects_for_instance`, `get_instance_for_generated_object`, `get_pattern_definition` (todas `IsReadOnly`, registradas en el bloque `// Patrones` de `ToolRegistry`). Referencia `Artech.Packages.Patterns.Sdk` agregada en `GxBrain.Artech.props` solo para `GxBrain.Nexus.Tools`. Las tools aceptan cualquier patrón instalado (default `WorkWithPlus`, alias `WW+`).

### Hipótesis de §2.2 tras la reflexión (Fase 0 parcial)

| [H] | Estado | Detalle |
|---|---|---|
| 1. Acceso al motor | **Resuelta por reflexión** | `Artech.Packages.Patterns.PatternEngine` es una clase `static` pública (no instanciable): `PatternEngine.Patterns` y `GetPatternDefinition(Guid|string)` son estáticos. No se necesita servicio del IDE. **En vivo:** que `Patterns` venga poblado (se loguea `[Patterns] PatternEngine.Patterns ... devolvió N definiciones`). |
| 2. `GetAll`/`GetInstancesKeys` | **Requiere prueba en vivo** | Las firmas existen (`GetInstancesKeys(KBModel, PatternDefinition)`, `GetInstances(KBModel, PatternDefinition, OpenOptions)`). Si funcionan y el costo de abrir cada instancia queda en el log `[Patterns][H2]`. |
| 3. `GeneratedObjects` con objetos no generados | **Requiere prueba en vivo** | Se loguea la cantidad (`[Patterns][H3]`); no se filtra por `Generate`. |
| 4. Apertura sin dirty / sin `ApplyPattern` | **Parcial** | Por reflexión: `PatternInstance.OpenOptions { Default, SkipUpdate }` (usado en `GetInstances`); `PatternInstance.Get(KBObject, Guid)` no acepta `OpenOptions`; `KBObject.Dirty` existe. **En vivo:** `[Patterns][H4]` loguea `Dirty` de padre e instancia antes/después de abrir y de `ToXmlDocument()`. Gate: si aparece `Dirty=true`, rediseñar la apertura. |
| `InstanceObjects` desde el plugin | **Resuelta por reflexión (negativa)** | La clase `Engine.InstanceObjects` es pública pero sin constructor público ni miembro estático que la entregue; no se puede obtener rol real ni `originPath`. Respaldo implementado: `PatternInstance.GeneratedObjects` + `InstanceManager.IsInstanceObject/GetInstance` + rol por plantilla de nombre (`PatternRoleMatcher`, heurística). `includeOrigin` del §3.4 queda fuera. |
| `IPatternObject` (§2.2) | Sin evaluar | No se usa. |

### Solo verificable en vivo
- `PatternEngine.Patterns` poblado y nombre exacto de la definición WW+ (`WorkWithPlus`).
- `PatternInstance.Get(WWP_Parameter, <id WW+>)` devuelve la instancia; `GetInstances`/`GetInstancesKeys` funcionan.
- `PatternInstancePart.ToXmlDocument()`: forma real del XML (raíz, namespace, atributos) frente al fixture del test; tamaño típico.
- `Dirty` antes/después; ausencia de regeneración o conversión de versión (`PatternVersion` vs. instalada).
- `InstanceManager.IsInstanceObject/GetInstance` para `WWP_ParameterWW` y `null`/false para un objeto normal.
- Que `GeneratedObjects` liste `WWP_ParameterWW` y que el rol deducido por plantilla (`Selection`) sea correcto.

### 8.x Corrección del rol por settings (2026-12-21, build 1841)
- Causa: la definición usa prefijo (`WW{Parent.Name}`), pero la KB de prueba nombra con sufijo (`WWP_ParameterWW`, `...WWGetFilterData`, `...WWDS`), configurable en los settings del patrón.
- Esquema (`WorkWithPlusSettings.xml`, ElementType `Objects`, atributos con marcador `<Object>`): `View`, `ExtraView`, `Selection`, `ExtraSelection`, `AssociationSelection`, `Association`, `Prompt`, `PromptMultiple`, `Export`, `ExportReport`, `ExportCSV`, `ImportExcel`, `ImportCSV`, `DataSelector`, `TitleFilterServiceProc`, `LoadDVCombo`, `CalculateGroupTotalizers`, `LoadDynamicSectionData`.
- `PatternAccess.GetSettingsTemplates` (solo lectura, loguea Dirty) -> `PatternSettingsNaming.FromSettingsXml` -> `PatternRoleMatcher.Resolve` (settings, luego definición, luego null). Mapeo atributo->rol en `PatternSettingsNaming` (p.ej. `DataSelector`->`GridDataSelector`, `TitleFilterServiceProc`->`GridTitleFilterProc`). Sin settings legibles: sigue con la definición.
- Pendiente en vivo: verificar que `WWP_ParameterWW`=Selection, `WWP_ParameterWWGetFilterData`=GridTitleFilterProc, `WWP_ParameterWWDS`=GridDataSelector (logs `[Patterns][Rol]`).

### 8.y Fase 5: contexto Cortex (2026-12-21, build 1842)
- Contrato (decisión): en vez de añadir `PatternInfo` a `KbObjectInfo` (que se lee en lote con `ReadAll`), se agregó `IPatternInfoReader.Read(name, type)` + DTO `PatternInfo`/`PatternGeneratedItem` en Cortex; así el cálculo es solo para el objeto en foco (riesgo de costo §6.6). Campos: `pattern`, `role`, `roleSource`, `instanceName`, `parent`, `parentType`, `IsGenerated`, `GeneratedObjects`.
- Nexus: `KbPatternInfoReader` (usa `PatternAccess`, `PatternRoleMatcher`, `InstanceManager`; generado -> rol; padre -> `PatternInstance.Get` solo si el tipo está en `ParentTypes`) + `UiPatternInfoReader` (hilo de UI). Cableado en `GxBrainCoordinator.PanelWiring.cs`.
- Cortex: `ContextService.BuildPatternContext` -> `PatternContextFormatter` (tope 8192 chars) -> `ContextAssemblyInput.PatternContext` -> sección `## Patrón del objeto (WW+/patrones)` en el bloque fresco y sección `patternContext` del envelope. No pasa por `KnowledgeBudget` (tope propio). Sin patrón o error del SDK: sin bloque, Warn, el contexto se arma igual.
- Tests: `PatternContextTests` (6) con fake; Cortex 77/77.
- Verificar en vivo (log): `[Patterns][Contexto] 'WWP_ParameterWW': bloque generado agregado (N chars, patrón=WorkWithPlus, instancia=...)` y `[Patterns][Contexto] 'WWP_Parameter': bloque padre agregado (...)`; fallo: `[Patterns][Contexto] '<obj>': no se pudo leer el patrón, se omite el bloque: ...`.

### 8.z Fases 3, 4 y 6 (2026-12-28, sin build oficial ni prueba en vivo)
- Fase 3: `get_wwp_settings`. Falta `get_pattern_element_schema`: necesita el esquema instalado con WW+.
- Fase 4: `find_wwp_usage`. `list_installed_patterns` no se hizo: `get_pattern_definition` ya devuelve `installedPatterns`.
- Fase 6: conocimiento WorkWith reescrito. `DetectPatterns` sin cambios: depende de la pregunta 5 de §7.
- Verificar en vivo: secciones reales de los settings, `Dirty` sin cambios, y tiempo de `find_wwp_usage` en una KB grande.
