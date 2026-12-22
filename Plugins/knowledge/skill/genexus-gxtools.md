<!-- skill -->
# GxTools — Skill de uso del MCP de GxBrain

Referencia detallada de cada tool (parámetros, respuestas, ejemplos): `knowledge/rag/genexus-gxtools-rag.md`.

Este skill sirve a dos lectores. Donde difieren se indica **[Cliente externo]** (Claude Code u otro cliente MCP) o **[Chat GxBrain]** (LLM del chat interno del plugin). Lo que no lleva marca aplica a ambos.

## 1. Qué es y requisitos

GxBrain es un plugin de GeneXus 18 que expone la KB abierta como un servidor MCP por HTTP: 89 tools reales (lectura, escritura, patrones/WorkWithPlus, XPZ, papelera, diseño, documentación, login) y 9 tools sintéticas del flujo de escritura. Requisitos:

- GeneXus 18 abierto con **una KB cargada** (sin KB activa las tools responden "No hay KB activa").
- Plugin GxBrain cargado (el servidor MCP arranca con la KB y escribe su puerto en un archivo).
- El cliente corre en la misma máquina (`localhost`, sin autenticación).

## 2. Conexión desde un cliente externo [Cliente externo]

**Paso 1 — Averiguar el puerto.** No es fijo: es `5100 + hash(ruta de la KB)` (rango 5100-5999) o un puerto libre si ese está ocupado. Hay que leerlo del archivo:

`<carpeta del ambiente de la KB>\web\GxBrain\mcp_port.txt`

Contiene solo el número de puerto en texto (ejemplo: `5572`), sin saltos ni formato. El ambiente es la carpeta del ambiente activo dentro de la carpeta de la KB (por ejemplo `C:\Models\MiKB\NETSQLServer002\web\GxBrain\mcp_port.txt`). Si no sabes la ruta, búscala: `dir <carpeta de la KB>\*\web\GxBrain\mcp_port.txt` (PowerShell: `Get-ChildItem <carpeta de la KB> -Recurse -Filter mcp_port.txt`); si hay varios ambientes, usa el modificado más recientemente. Si no existe, GeneXus no está abierto con esa KB: pídeselo al usuario.

**Paso 2 — Registrar el servidor** (comando de la documentación de Claude Code; `--transport http` y la URL van tal cual):

```
claude mcp add --transport http gxbrain http://localhost:<puerto>/mcp
```

Alternativa por proyecto (`.mcp.json` en la raíz):

```json
{ "mcpServers": { "gxbrain": { "type": "http", "url": "http://localhost:<puerto>/mcp" } } }
```

Notas verificadas en el código del servidor:
- La ruta no se valida: `/mcp`, `/` o cualquiera funcionan; solo `POST /context/prompt` es un endpoint aparte. Un `GET` devuelve 405 (esperado, el servidor no ofrece stream).
- No hay autenticación HTTP ni token en la conexión; el acceso a las tools lo controla el login con GitHub (paso 2b).
- Header opcional `X-GxBrain-Origin: chat|terminal`. Sin header se asume `terminal`, que es lo correcto para un cliente externo; no lo agregues.
- Sesión MCP: basta `initialize` y luego `tools/list` / `tools/call`; el servidor no devuelve `Mcp-Session-Id` ni lo exige (probado en vivo).
- Si el puerto cambia (GeneXus reiniciado u otra KB), vuelve a leer `mcp_port.txt` y re-registra (`claude mcp remove gxbrain` y `add` de nuevo). Tras registrar, reinicia la sesión de Claude Code para que cargue las tools.

**Paso 2b — Iniciar sesión (obligatorio antes de usar cualquier otra tool).** GxBrain exige una sesión de GitHub. **Sin sesión de GitHub GxBrain no hace nada: el chat, las tools (incluido `tools/list`, que solo muestra las de login), el contexto y los agentes quedan bloqueados.** Todo `tools/call` (salvo las 4 tools de login) responde: "GxBrain requiere iniciar sesión con GitHub. Llama a gxbrain_login.". Flujo:

1. Llama a `gxbrain_login`. Si ya hay sesión, devuelve el usuario (`status: logged_in`) y puedes seguir.
2. Si no, devuelve `userCode` y `verificationUri`. Dile al usuario que abra la URL (`https://github.com/login/device`) e ingrese el código. No lo hagas tú.
3. Llama a `gxbrain_login_status` cada pocos segundos hasta que devuelva `logged_in` (`waiting_for_code` = sigue esperando; `failed` = código vencido o acceso denegado: repite `gxbrain_login`).
4. `gxbrain_whoami` muestra la cuenta y si la sesión está validada con GitHub o es la guardada sin conexión. `gxbrain_logout` cierra la sesión.

La sesión se guarda una sola vez por usuario de Windows (independiente de la KB) y es la misma que usa el chat de GeneXus; normalmente ya estará iniciada.

**Paso 3 — Verificar.** (Con la sesión iniciada.) Ejecuta `tools/list` (deben aparecer ~98 tools; si el cliente lo pidió antes de iniciar sesión solo verás las 4 de login: reconecta el servidor `gxbrain`, en Claude Code con `/mcp`) o una lectura simple: `list_open_objects` o `get_kb_info`. Si responde "No hay KB activa", falta abrir una KB en GeneXus.

## 3. Reglas de oro

1. **Lee antes de escribir.** Para tareas que involucran código GeneXus llama `get_context(prompt)` PRIMERO: entrega leyes, patrones, skills del tipo de objeto y el contenido real del objeto en foco. No escribas código GeneXus de memoria.
2. Confirma que el objeto existe (`check_object_exists`) y lee su estado (`get_object_context`, `get_*_part`) antes de modificar. Nunca supongas que existe.
3. Si el usuario dice "ya lo corregí / vuelve a intentar", o una escritura falló: vuelve a leer el objeto. Nunca operes sobre estado viejo.
4. No inventes: tipos, parts, tools ni parámetros fuera de este documento. Si una tool devuelve error, repórtalo tal cual; no inventes otra explicación.
5. Respeta los límites: `description` ≤ 256 caracteres (se rechaza, no se trunca); nombres de objeto/atributo/variable según los límites de la KB activa (los schemas de las tools incluyen el valor real; usa el nombre MÁS CORTO que describa el elemento).
6. **Escribe SIEMPRE con `validate_plan` → `apply_plan`** (sección 4). Nunca llames las tools de escritura sueltas (sección 5).
7. No llames tools para conversación pura (saludos, confirmaciones, conocimiento general que no depende de la KB).
8. **Objetos de patrones (WorkWithPlus).** Si el objeto pudiera ser generado por un patrón (nombres WW*, View*, *DS, *GetFilterData...), verifícalo con `get_instance_for_generated_object` y lee la instancia con `get_pattern_instance` antes de modificarlo.

## 4. Flujo de escritura (crear o modificar)

1. **`validate_plan(actions)`** — `actions` es un **string** que contiene un array JSON: `[{"tool":"<tool_de_escritura>","parameters":{...}}, ...]`. El plugin hace un DryRun real contra GeneXus, corrige el plan y lo devuelve.
   - **[Cliente externo]** la respuesta es síncrona: texto con `planId: <id>`, una sección **"=== PARA EL USUARIO (mostrar tal cual) ==="** (resumen + código real en bloques ```genexus) y una "INSTRUCCIÓN INTERNA" (no mostrar). Si el plan es rechazado, la respuesta explica por qué: corrige y vuelve a validar.
   - Si el plan toca **2 o más objetos distintos**, `validate_plan` responde con una propuesta de **fases** y un `planId` de fases: preséntala al usuario, `confirm_phases(planId)` tras su aprobación y luego valida/aplica cada fase con su `validate_plan`/`apply_plan` (usa `get_phase_status` para ver el avance, `abort_phases` para cancelar y revertir). También puedes llamar `propose_phases(phases)` antes (`phases` = string JSON `[{"number":1,"description":"...","objectNames":["Obj"],"scope":"..."}]`, mínimo 2 fases).
2. **Muestra al usuario** el plan (la sección "PARA EL USUARIO", con el código completo) y **pregunta si aprueba**. No sigas sin un sí explícito.
3. **`apply_plan(planId)`** — aplica exactamente el plan validado (re-valida por seguridad). Alternativa sin planId: `apply_plan(actions)` con el mismo formato de string JSON. **MODIFICAR** un objeto existente abre en GeneXus una ventana de **diff** que el usuario debe aprobar (la llamada espera hasta que decida; si lo rechaza, no se aplica nada). **CREAR** objetos se ejecuta directo.
4. Informa el resultado según la respuesta de `apply_plan`. Para confirmar, relee el objeto.

Reglas del flujo:
- El `planId` expira cuando llega el siguiente prompt del usuario en el chat del panel de GxBrain. Si `apply_plan` responde que el plan no existe o expiró (`unknown_plan_id`), vuelve a validar. Un plan ya aplicado no se reaplica.
- Orden dentro de `actions`: primero `create_object`, luego sus variables/atributos/items, y al final el código (`set_part_content`, `add_rule`, `add_event`).
- `validate_plan`/`apply_plan` solo aceptan tools de escritura (columna "escribe" de la sección 7).
- **[Chat GxBrain]** la respuesta de `validate_plan` trae un JSON `{"actions":[...],"explanation":"..."}`: cópialo tal cual en tu respuesta final (el chat arma la tarjeta Aprobar/Rechazar); no hay paso de texto "¿aprueba?" ni llamas `apply_plan`.
- **Agentes autónomos** (no son el cliente ni el chat): `validate_plan` es asíncrono (`{"status":"validating","planId"}` y luego `get_plan_status(planId)`; `unknown_plan_id` = id inexistente, no sigas consultando), sin aprobación humana, y solo pueden escribir sobre el objeto que los disparó con una lista corta de tools (`doc/agent-write-policy.md`). No `create_object`, `delete_object`, `rename_object` ni `move_object_to_folder`.

## 5. Trampa del lote (no llamar escrituras sueltas)

Si llamas directamente una tool de escritura (p. ej. `add_variable`) en vez de pasar por `validate_plan`/`apply_plan`, la respuesta es `{"batched":true,"tool":"add_variable","pendingCount":N}`. **No se escribió nada todavía**: la acción queda en un lote en memoria que se aplica después (en la siguiente lectura por MCP o en el siguiente prompt del chat del panel), sin el plan validado ni la aprobación del usuario, y se pierde si se cierra GeneXus o se reinicia el coordinador. Por eso, como cliente externo, **NUNCA escrituras sueltas**. Excepciones que se ejecutan de inmediato: `delete_object`, `restore_object` y `table_manage_index` con `action=list` (lectura). Si ves `batched:true`, no digas "listo": avisa al usuario que quedó diferido.

## 6. Ejemplos end-to-end

Los `actions` van como string; aquí se muestran como JSON para legibilidad (en la llamada real, el valor de `actions` es el array serializado a string). `objectType` se puede omitir si el nombre es único (se auto-detecta), pero es mejor indicarlo.

**(a) Cambiar solo la descripción de una variable**

Lectura previa: `get_variables_part {"objectName":"PCalcular","objectType":"Procedure"}` (confirma que `Total` existe).

```
validate_plan  {"actions":"[{\"tool\":\"update_variable\",\"parameters\":{\"objectName\":\"PCalcular\",\"objectType\":\"Procedure\",\"variableName\":\"Total\",\"description\":\"Total de la factura con impuestos incluidos\"}}]"}
```
→ mostrar el plan → usuario aprueba →
```
apply_plan     {"planId":"<planId devuelto>"}
```
(`dataType`, `length` y `decimals` se omiten porque no cambian; hace falta al menos un cambio.)

**(b) Agregar una regla sin borrar las existentes**

Lectura previa: `get_rules_part {"objectName":"Cliente","objectType":"Transaction"}`.

```
validate_plan  {"actions":"[{\"tool\":\"add_rule\",\"parameters\":{\"objectName\":\"Cliente\",\"objectType\":\"Transaction\",\"rule\":\"Error('El nombre es obligatorio') if ClienteNombre.IsEmpty();\"}}]"}
```
→ aprobar el plan → `apply_plan {"planId":"..."}` → aprobar el diff en GeneXus.

**(c) Crear un Procedure con una variable y su código**

```
validate_plan  {"actions":"[
 {\"tool\":\"create_object\",\"parameters\":{\"objectName\":\"PTotalVentas\",\"objectType\":\"Procedure\",\"description\":\"Calcula el total de ventas de un cliente\"}},
 {\"tool\":\"add_variable\",\"parameters\":{\"objectName\":\"PTotalVentas\",\"objectType\":\"Procedure\",\"variableName\":\"Total\",\"dataType\":\"Numeric\",\"length\":12,\"decimals\":2,\"description\":\"Acumulador del total de ventas\",\"columnTitle\":\"Total\"}},
 {\"tool\":\"set_part_content\",\"parameters\":{\"objectName\":\"PTotalVentas\",\"objectType\":\"Procedure\",\"partName\":\"SourcePart\",\"content\":\"&Total = 0\\nFor Each\\n    &Total += VentaImporte\\nEndFor\"}}
]"}
```
→ mostrar plan y código → aprobación → `apply_plan {"planId":"..."}`. Todo es un solo objeto, así que no se divide en fases.

## 7. Catálogo por categoría

**Negrita** = parámetro obligatorio. `objectType` es opcional en casi todas (se auto-detecta) salvo donde se indica. "escribe" = tool de escritura (solo por `validate_plan`/`apply_plan`).

**Contexto y navegación (lectura)**
- `get_context(**prompt**)` sintética — contexto GxBrain para una tarea.
- `get_kb_info()`, `get_active_environment()`, `list_open_objects()`.
- `check_object_exists(**objectName**, objectType)`, `get_object_type(**objectName**)`, `get_object_context(**objectName**, objectType)`, `get_available_parts(**objectType**)`, `get_object_properties(**objectName**, objectType)`.
- `search_kb_objects(nameFilter, objectType, descriptionFilter, maxResults)`, `list_objects_by_type(**objectType**, maxResults)`, `open_kb_objects(**nameFilter**, objectType)` (abre en el IDE), `find_attribute_usage(**attributeName**)`.

**Lectura de parts**
- `get_source_part`, `get_rules_part`, `get_events_part`, `get_variables_part` (cada una: **objectName**, objectType). `get_variables_part` devuelve nombre, `description`, tipo, longitud y base (Domain/Atributo).
- `get_part_content(**objectName**, objectType, **partName**)` — SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart, FormPart, TablePart, IndexPart, SDTPart, DocumentationPart.
- `get_form_layout(**objectName**, objectType)`, `validate_part_syntax(**objectName**, objectType, **code**, partName, pendingVariables)` — valida sin escribir.

**Patrones / WorkWithPlus (lectura)** — leen la instancia real del patrón y sus objetos generados; nunca aplican el patrón ni abren editores. `patternName` por defecto es WorkWithPlus (alias `WW+`); sirve también para WorkWith, WorkWithDevices u otro patrón instalado.
- `list_pattern_instances(patternName, parentType, nameContains, includeCounts, maxResults)` — instancias aplicadas en la KB: instancia, padre, tipo, módulo, fechas.
- `get_pattern_instance(**objectName**, objectType, patternName, format, path, maxDepth, maxNodes, maxChars)` — contenido de la instancia (grillas, filtros, órdenes, acciones, atributos). `objectName` = padre (ej. la Transaction) o nombre de la instancia. `format`: `tree` (default) o `xml`; `path` (ej. `instance/level/selection`) para pedir solo un sub-árbol.
- `get_generated_objects_for_instance(**objectName**, objectType, patternName, includeType)` — objetos que genera el patrón (ej. WWCliente, ViewCliente, procedimientos, SDTs) con rol, origen del rol (`roleSource`) y sus parts legibles con la tool que las lee (`readableParts`).
- `get_instance_for_generated_object(**objectName**, objectType)` — dice si un objeto es generado por un patrón y de qué instancia/padre viene.
- `get_pattern_definition(patternName)` — versión del patrón, tipos de padre permitidos y objetos que genera (rol, tipo, plantilla de nombre).

Flujo típico para un objeto WW+: `get_instance_for_generated_object` → `get_pattern_instance` del padre → leer el código del generado con las tools de `readableParts` (`get_events_part`, `get_variables_part`, `get_source_part`, `get_form_layout`).

**Escritura de parts (escribe)**
- `set_part_content(**objectName**, objectType, **partName**, **content**)` — REEMPLAZA todo. partName: SourcePart, RulesPart, EventsPart, ServiceGroupSourcePart, DocumentationPart.
- `add_rule(**objectName**, objectType, **rule**)`, `add_event(**objectName**, objectType, **eventName**, **eventCode**)` — agregan sin borrar.
- `add_variable(**objectName**, objectType, **variableName**, dataType, length, decimals, basedOnDomain, basedOnAttribute, **description**, **columnTitle**)`.
- `add_sdt_variable(**objectName**, objectType, **variableName**, **sdtName**, isCollection, sdtModule, **description**)`.
- `update_variable(**objectName**, objectType, **variableName**, dataType, description, length, decimals)` — al menos un cambio; `dataType` solo si cambia el tipo.
- `remove_variable(**objectName**, objectType, **variableName**)`.
- `update_object_property(**objectName**, objectType, **propertyName**, **propertyValue**)` — Description (≤256), SecurityLevel, BusinessComponent, CallProtocol…
- `suggest_code_hunks(**objectName**, objectType, **partName**, **agentName**, **hunks**)` — para agentes; inserta como comentario atribuido.

**Objetos (escribe)**
- `create_object(**objectName**, **objectType**, **description**)` — `temporary` es de uso interno, no lo uses.
- `rename_object(**objectName**, objectType, **newObjectName**)`, `move_object_to_folder(**objectName**, objectType, **targetFolder**)` (nombre exacto del Módulo o Folder destino; no acepta rutas con puntos).
- `delete_object(**objectName**, objectType, **confirm**=true)` — va a la papelera, restaurable (`skipRecycleBin` es interno). Se ejecuta de inmediato.
- Papelera: `list_recycle_bin()`, `restore_object(**objectName**, **objectType**)` (escribe, inmediato), `empty_recycle_bin(**confirm**)` (irreversible; pide confirmación al usuario antes).

**Transaction y tablas**
- Lectura: `get_transaction_attributes(**objectName**, **objectType**, levelIndex)`, `get_transaction_levels(**objectName**, **objectType**)`.
- Escribe: `add_transaction_attribute(**objectName**, **objectType**, **attributeName**, dataType, length, decimals, isPrimaryKey, isNullable, **description**, **columnTitle**, levelIndex)`, `add_transaction_level(**objectName**, **objectType**, **levelName**, **keyAttributeName**, dataType, length, decimals, parentLevelIndex, **description**)`, `remove_transaction_attribute(**objectName**, **objectType**, **attributeName**, deleteGlobal)`.
- `table_manage_index(**objectName**, **objectType**, **action**=list|create|drop, indexName, columns, isUnique, levelIndex)` — `list` es lectura inmediata; `create` (indexName y columns obligatorios en ese caso) y `drop` (indexName) escriben. `levelIndex` por defecto 0 (nivel raíz); para otro nivel pásalo o usa `objectType=Table`.

**SDT y Domain**
- Lectura: `get_sdt_structure(**objectName**)`, `get_sdt_items(**objectName**)`, `get_domain_values(**objectName**)`.
- Escribe: `add_sdt_item(**objectName**, **itemName**, dataType, length, basedOnDomain, basedOnSdt, sdtModule, isCollection, **description**)` — `dataType`, `basedOnDomain` y `basedOnSdt` son mutuamente excluyentes; `add_sdt_level(**objectName**, **levelName**, isCollection, collectionItemName, parentLevelName)`.

**UI, ExternalObject, Menu, Theme (escribe)**
- `set_webform_content(**objectName**, objectType, **content**)`, `set_usercontrol_source(**objectName**, screenTemplate, propertiesXml)`, `add_external_method(**objectName**, **methodName**, returnType, length, isCollection, description, externalType)`, `add_menu_option(**objectName**, **description**, targetObject, targetType, callType)`, `add_dataselector_condition(**objectName**, **condition**, definedByAttribute)`, `add_urlrewrite_rule(**objectName**, **friendlyName**, **targetObject**)`, `add_theme_color(**objectName**, **colorName**, **colorHex**)`, `add_theme_style(**objectName**, **css**)`.

**XPZ**
- Lectura: `read_xpz(**filePath**)`, `open_xpz_objects(**filePath**)`, `export_objects_xpz(**filePath**, objectType, objectNames, objectSpecs, groupByType, onlyStructure, excludeParts)`, `export_refs_xpz(**objectName**, objectType, **direction**=calls|callers|both, **filePath**, onlyStructure)`.
- Escribe: `import_xpz(**filePath**, overwrite)`.

**Historial y memoria (lectura)**
- `get_object_history(**objectName**, objectType, max_results)`, `get_object_version(**objectName**, objectType, **versionId**)`, `get_recent_history(count)`, `search_history(**query**, max_results)`, `get_usage_stats(scope)`.

**Documentación**
- `generate_kb_report(view, sketch, animate, shadow)` sintética — reporte completo de la KB (HTML + SVG); úsala cuando pidan documentar la KB.
- `generate_kb_documentation(**scope**, objectName, objectType, maxObjects, view)` — extrae metadata estructurada; `save_kb_documentation(**reportType**, **markdown**, mode, isFinal)` guarda un reporte `.md` en `web/GxBrain/docs` del ambiente.

**Diseño / Design System (escribe salvo las de lectura)**
- Lectura: `list_designs`, `list_dsos`, `list_controls`, `describe_design(**name**)`, `dump_dso(**name**)`, `describe_control(**controlName**)`, `get_design_class(**name**, **className**)`.
- Escribe: `create_design(**name**, source, **tokensJson**, baseLibrary)`, `apply_design(dsoName, masterName)`, `create_home(homeName, dsoName, masterName, title, cards, tableRows)`, `create_masterpage(xpzPath, brand)`, `import_template(**url**, dsoName, analyzeOnly)`, `cleanup_design(includeMaster)`.

**Otras escrituras:** `create_datastore(**name**, **serverName**, **databaseName**, **userId**, **userPassword**, port, mysqlVersion, generateComments)` (solo MySQL).

**Sintéticas del flujo:** `validate_plan(**actions**)`, `apply_plan(planId | actions)`, `get_plan_status(**planId**)` (agentes), `propose_phases(**phases**)`, `confirm_phases(**planId**)`, `get_phase_status()`, `abort_phases()`.

## 8. Parts por tipo de objeto y valores de `partName`

| Tipo | Source | Rules | Events | Variables | Table | Index | WebForm | Form | SDT |
|------|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|
| Transaction / BC | — | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | — | — |
| WebPanel | — | ✓ | ✓ | ✓ | — | — | ✓ | — | — |
| Panel / WorkPanel | — | ✓ | ✓ | ✓ | — | — | — | ✓ | — |
| Procedure / DataProvider / Report | ✓ | ✓ | — | ✓ | — | — | — | — | — |
| MasterPage | ✓ | ✓ | ✓ | ✓ | — | — | ✓ | — | — |
| DataSelector | — | ✓ | — | — | — | — | — | — | — |
| DataView | ✓ | — | — | — | — | — | — | — | — |
| URLRewrite | — | ✓ | — | — | — | — | — | — | — |
| SDT | — | — | — | — | — | — | — | — | ✓ |
| Table | — | — | — | — | ✓ | ✓ | — | — | — |
| API | ServiceGroupSourcePart | — | — | ✓ | — | — | — | — | — |
| ExternalObject | EXOStructurePart (se edita con `add_external_method`) | | | | | | | | |

`DocumentationPart` (texto libre) existe en: Procedure, DataProvider, Report, Transaction, BC, WebPanel, WorkPanel, Panel, DataSelector, DataView, URLRewrite, SDT, API.

Sin parts editables (solo propiedades): Query, Domain, Module, Folder, Menu, Theme, UserControl, Dashboard, Image, Document, WebComponent (según el registro de la tool), entre otros. Una part inexistente para el tipo da error con la lista de parts disponibles.

`partName` de `set_part_content`: `SourcePart` (Procedure, DataProvider, Report, DataView, MasterPage), `RulesPart`, `EventsPart` (Transaction, WebPanel, Panel), `ServiceGroupSourcePart` (API), `DocumentationPart`.

Para modificar código: "agregar/añadir/al final" → `add_rule`/`add_event` (preservan lo existente); "reemplazar/cambiar todo" → `set_part_content` (lee antes: borra todo). Formato de EventsPart: `Event 'Nombre' ... EndEvent`; en SDT/collections anteponer `&Item = new()` antes de asignar y `&Coleccion.Add(&Item)` al final.

**`create_object` — tipos:** funcionan Transaction, Procedure, DataProvider, Report, WebPanel, Panel, WorkPanel, SDT, Domain, DataSelector, DataView, URLRewrite, Theme, Menu, ExternalObject, UserControl, Folder, API, Module. Un Transaction se crea con atributo clave `{nombre}Id` automático; un SDT con un item inicial `Item` VarChar(50). BC no se crea: se habilita la propiedad BusinessComponent de una Transaction con `update_object_property`. No soportados para creación directa: MasterPage (usar `create_masterpage`), Query, Dashboard, Document, WorkWith, Table, Image.

## 9. Límites y errores comunes

**Tipos de dato (`dataType`)** — al escribir (`add_variable`, `update_variable`, `add_sdt_item`, `add_transaction_attribute`) se aceptan, sin distinguir mayúsculas: `VarChar`, `Numeric`, `Date`, `DateTime`, `Boolean`, `GUID`. Para un SDT usa `add_sdt_variable`; para basar en un atributo, `basedOnAttribute`. Al leer (`get_variables_part`) el servidor devuelve el nombre interno: `NUMERIC`, `VARCHAR`, `CHARACTER`, `LONGVARCHAR`, `DATE`, `Boolean`, `GX_SDT`, `GX_EXTERNAL_OBJECT`, `GX_USRDEFTYP`. `CHARACTER` y `LONGVARCHAR` aparecen en la lectura pero no se aceptan al escribir. `get_variables_part` no indica hoy si una variable es colección ni el nombre del SDT: no lo deduzcas, pregunta o lee el código que la usa.

| Situación | Qué hacer |
|---|---|
| "No hay KB activa" | Abrir una KB en GeneXus; no reintentar en bucle. |
| Falta parámetro obligatorio | Revisar el catálogo (negrita) y reenviar completo; en `add_variable`/`add_transaction_attribute` son obligatorios `description` y `columnTitle`. |
| `description` > 256 | El error da el máximo exacto; acórtala (no se trunca sola). |
| Nombre demasiado largo | Usa el límite de la KB indicado en el schema de la tool; elige un nombre más corto. |
| Tipo de objeto desconocido / part inválida | El error lista tipos o parts válidos; consulta `get_available_parts`. |
| `batched:true` | Escribiste suelto: nada se aplicó aún. Usa `validate_plan` → `apply_plan` (sección 5). |
| `unknown_plan_id` / plan expirado / "no hay plan" | El `planId` ya no existe (expira con el siguiente prompt del chat del panel, o nunca existió): vuelve a validar. |
| Plan rechazado por `validate_plan` | Lee la explicación, corrige el plan y revalida. No lo fuerces con escrituras sueltas. |
| El usuario rechaza el diff | No se aplicó nada; pregunta qué cambiar. |
| Error de validación al guardar | Relee el objeto y sus parts relacionadas (especialmente Variables) antes de reintentar. |

## 10. Qué no puede hacer

- Query no tiene parts editables. Los patrones (WorkWithPlus, WorkWith) se pueden **leer** (instancias, objetos generados, definición) pero no aplicar ni crear: GxBrain no aplica patrones ni edita la instancia. No edites un objeto generado sin avisar: los cambios se pierden al re-aplicar el patrón (verifícalo con `get_instance_for_generated_object`).
- `create_datastore` solo MySQL. `import_xpz`/diseño modifican la KB: usa los mismos cuidados de aprobación.
- No hay tool para compilar/generar ni ejecutar objetos.
- No inventes datos de la KB: todo dato debe venir de una tool.

## 11. Uso desde el chat de GxBrain [Chat GxBrain]

- El LLM del chat **no ejecuta escrituras directamente**: para crear/modificar llama `validate_plan` y responde con el JSON `{"explanation":"...","actions":[{"tool":"...","parameters":{...}}]}` (el array `actions` completo, nunca vacío; el chat muestra la tarjeta Aprobar/Rechazar y después abre el diff si el objeto ya existe).
- Pedidos que tocan 2+ objetos se dividen en fases (tarjeta de fases con botones); una fase por vez.
- Preguntas puras (sin escritura) se responden con lecturas y texto; no se llama `validate_plan`.
- `get_context` ya lo arma el pipeline del chat; llámalo solo si el turno lo pide. Aplican además las leyes del tono configurado y el formato de respuesta del chat.
- Re-lectura: tras "ya lo corregí" o un error de validación, relee el objeto antes de responder; nunca operes sobre estado viejo.
