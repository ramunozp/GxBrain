<!-- creado por RAMP -->
# GxTools — Referencia Completa (89 tools + 9 sintéticas)

Todas las tools operan sobre la KB activa en `UIServices.KB.CurrentKB.DesignModel`. Sin KB abierta responden "No hay KB activa en el IDE de GeneXus.".
Las tools reales retornan `{ success: bool, data: object | null, error: string | null }`; por MCP el texto de la respuesta es el `data` serializado (o el error, con `isError=true`).
Guía operativa (conexión, flujo de escritura, ejemplos): `knowledge/skill/genexus-gxtools.md`.

Convención de las tablas: ✓ = obligatorio, — = opcional. "escribe" = tool de escritura: por MCP debe ir dentro de un plan (`validate_plan` → `apply_plan`), nunca suelta (ver "Trampa del lote").

---

## Política de Uso de Tools

### Cuándo NO llamar tools

**Responde DIRECTAMENTE (sin tool) cuando:**
- Conversación pura: saludos, despedidas, "gracias", "?"
- Símbolos solos o repetidos sin texto: ".", "..", ". .", "!!", "??", "...", "?"
- Conocimiento general: "qué es GeneXus", "para qué sirve..."
- Emociones o comentarios: "esto está bueno", "no entiendo"
- El usuario solo confirma o niega

**Llama una tool SOLO cuando:**
- El usuario pide ver, crear, modificar o eliminar algo en la KB
- Necesita datos específicos de la KB (historial, listas, contenido)
- La solicitud menciona objetos, atributos o tablas por nombre

### Si no estás seguro, NO llames la tool.

---

## Reglas Anti-alucinación (Obligatorias)

### 1. Respuestas basadas SOLO en datos de tools
- NUNCA resumas o interpretes datos diferente a como los retornó la tool
- NUNCA agregues información que no esté en la respuesta
- Cita los datos textualmente

### 2. Si la tool retorna error
- Responde el error exactamente como lo retornó la tool
- NO intentes "arreglarlo" con otra explicación; corrige el parámetro señalado y reintenta, o informa al usuario

### 3. Si la tool retorna vacío
- Responde: "No hay datos disponibles"
- NO inventes registros o listas

### 4. Si la solicitud es ambigua
- USA `search_kb_objects` para ayudar al usuario a encontrar lo que busca
- NO asumas qué objeto o tipo quería

### 5. Permiso de incertidumbre
- "No encontré el objeto X" es válido
- "No tengo suficiente información" es válido
- Es mejor admitir ignorancia que inventar

### 6. Restricción de conocimiento externo
- Solo usa datos de las tools para consultas sobre la KB
- NO mezcles conocimiento general con datos específicos de la KB

---

## Límites generales

| Límite | Valor |
|---|---|
| `description` (objetos, variables, atributos, items, métodos) | ≤ 256 caracteres. Si se supera se **rechaza** (no se trunca) y el error indica el máximo exacto |
| Nombre de objeto | `SignificantObjectNameLength` de la KB (Transaction/Table usan `SignificantTableNameLength`). El valor real viene inyectado en el schema de la tool (`tools/list`); el DryRun no impone un número fijo (antes 23) |
| Nombre de atributo / variable / item de SDT | `SignificantAttributeNameLength` de la KB (también inyectado en el schema) |
| Siempre | Usa el nombre MÁS CORTO que describa el elemento; no te acerques al límite |

## Trampa del lote (escrituras sueltas por MCP)

Una tool de escritura llamada suelta no escribe: responde `{"batched":true,"tool":"...","pendingCount":N}` y deja la acción en un lote en memoria (se aplica en la siguiente lectura por MCP o en el siguiente prompt del chat del panel, sin plan validado ni aprobación; se pierde al cerrar GeneXus o reiniciar el coordinador). Se ejecutan de inmediato, sin lote: `delete_object`, `restore_object` y `table_manage_index` con `action=list`. Regla: **siempre `validate_plan` → `apply_plan`**.

---

## Tools sintéticas del flujo (9)

Las inyecta el servidor MCP (no son tools del SDK). `actions` y `phases` son **strings** que contienen un array JSON.

| Tool | Parámetros | Descripción |
|---|---|---|
| `get_context` | `prompt` ✓ | Contexto GxBrain para la tarea: leyes, patrones RAG, skills del tipo detectado, contenido actual del objeto en foco. Llamar primero antes de escribir código GeneXus |
| `validate_plan` | `actions` ✓ — string `[{"tool":"create_object","parameters":{...}}, ...]` | DryRun real + corrección del plan. Respuesta síncrona (chat/terminal): texto con `planId`, sección "PARA EL USUARIO" (resumen + código) e "INSTRUCCIÓN INTERNA". Agentes: asíncrona `{"status":"validating","planId"}` + `get_plan_status`. Con 2+ objetos distintos responde una propuesta de fases |
| `apply_plan` | `planId` (preferido) o `actions` | Aplica el plan aprobado (re-valida). MODIFICAR abre el diff en GeneXus que el usuario aprueba; CREAR va directo. El `planId` expira con el siguiente prompt del chat del panel |
| `get_plan_status` | `planId` ✓ | Agentes: resultado de la validación asíncrona; `unknown_plan_id` si el id nunca existió |
| `propose_phases` | `phases` ✓ — string `[{"number":1,"description":"...","objectNames":["Obj"],"scope":"..."}]` (mín. 2) | Propone fases para pedidos grandes; devuelve `planId` de fases |
| `confirm_phases` | `planId` ✓ | Inicia el plan de fases tras aprobación del usuario; devuelve la fase 1 |
| `get_phase_status` | — | Fase actual, total, alcance y resumen de lo aplicado |
| `abort_phases` | — | Cancela el plan de fases y revierte lo aplicado en la corrida |
| `generate_kb_report` | `view` (`funcional`/`tecnico`/`ambos`), `sketch`, `animate`, `shadow` | Pipeline de documentación completa de la KB (HTML + SVG) en `web/GxBrain/docs`; asíncrono |

---

## IDE (3 tools)

### `get_kb_info`
Info de la KB activa: nombre, ruta, connectionString (password enmascarado), sessionId. Sin parámetros.
```json
{ "tool": "get_kb_info", "parameters": {} }
```

### `get_active_environment`
Environment activo del IDE: `environmentPath`, `modelId`, `kbName`, `kbLocation`. Sin parámetros. Solo disponible dentro del IDE.

### `list_open_objects`
Lista los objetos abiertos en el IDE (`IDocumentManagerService.OpenedDocuments()`). Sin parámetros. Es una buena lectura simple para verificar la conexión.

---

## Navegación (9 tools)

### `check_object_exists`
Retorna `{ exists: bool, objectName, objectType }`.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | Nombre del objeto |
| `objectType` | string | — | Tipo (si se omite, busca en todos) |

```json
{ "tool": "check_object_exists", "parameters": { "objectName": "Cliente", "objectType": "Transaction" }}
```

### `get_object_type`
Tipo GeneXus de un objeto dado su nombre. Parámetro: `objectName` ✓. Respuesta: `{ objectName, objectType }`.

### `get_object_context`
Contexto completo: tipo, Parts disponibles, flags (`hasSourcePart`, `hasEventsPart`, etc.), descripción, módulo. Primer llamado al trabajar con un objeto nuevo.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Si se omite, se infiere desde la KB |

### `get_available_parts`
Parts disponibles para un tipo (registry estático; no requiere KB activa). Parámetro: `objectType` ✓. Respuesta: `availableParts[]`, `supportsSource`, `supportsEvents`, `supportsRules`, `supportsVars`, `supportsTable`, `supportsSdt`.

### `search_kb_objects`
Búsqueda por nombre parcial, tipo y/o descripción (todos opcionales).
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `nameFilter` | string | — | | Parcial, case-insensitive |
| `objectType` | string | — | | Filtrar por tipo |
| `descriptionFilter` | string | — | | Filtro por descripción |
| `maxResults` | integer | — | 50 | |

### `list_objects_by_type`
Lista objetos de un tipo (nombre, descripción, módulo). `objectType` ✓, `maxResults` (default 100).

### `get_object_properties`
Propiedades: descripción, SecurityLevel, GenerateObject, BusinessComponent, isMain, módulo. `objectName` ✓, `objectType` (auto-detecta).

### `open_kb_objects`
Abre en el editor del IDE los objetos cuyo nombre contenga el filtro (substring) y reporta los no encontrados. `nameFilter` ✓, `objectType`.

### `find_attribute_usage`
A qué tablas y Transactions pertenece un atributo (útil para resolver la tabla base de un For Each). `attributeName` ✓ (nombre exacto).

---

## Lectura de Parts (7 tools)

### `get_source_part`
Código fuente. Aplica a Procedure, DataProvider, Report, MasterPage, DataView. `objectName` ✓, `objectType`. Respuesta: `{ objectName, objectType, source }`.

### `get_rules_part`
RulesPart. Aplica a Transaction, BC, WebPanel, Panel, Procedure, DataProvider, Report, DataSelector, URLRewrite. Respuesta: `{ objectName, objectType, rules }`.

### `get_events_part`
EventsPart. Aplica a Transaction, BC, WebPanel, Panel, WorkPanel, MasterPage. Respuesta: `{ objectName, objectType, events }`.

### `get_variables_part`
VariablesPart. Aplica a Procedure, DataProvider, Transaction, WebPanel, Panel, Report, MasterPage, BC, DataSelector, API. Retorna por variable: `name`, `description`, `dataType`, `length`, y si está basada en Domain o Atributo (`basedOnAttribute`).

### `get_part_content`
Part genérico (valida que el tipo la tenga).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `partName` | string | ✓ | SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart, FormPart, TablePart, IndexPart, SDTPart, DocumentationPart |

### `get_form_layout`
Árbol de layout compacto del WebForm (tablas, grids, botones, campos, textblocks; sin estilos ni XML) de un WebPanel, WebComponent, Transaction o MasterPage; para wireframes. `objectName` ✓, `objectType`.

### `validate_part_syntax`
Valida código GeneXus contra el parser del IDE **sin modificar la KB**.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | Objeto de contexto |
| `objectType` | string | — | |
| `code` | string | ✓ | Código candidato |
| `partName` | string | — | EventsPart (default), RulesPart, SourcePart |
| `pendingVariables` | string | — | JSON array de variables que el plan creará antes: `{variableName, sdtName?, isCollection?, sdtModule?, dataType?, length?}` |

---

## Login con GitHub (4 tools)

GxBrain exige una sesión de GitHub. Sin sesión de GitHub GxBrain no hace nada: el chat, las tools (incluido `tools/list`, que solo muestra las de login), el contexto y los agentes quedan bloqueados. Tras iniciar sesión, si solo ves las tools de login, reconecta el servidor MCP. Cualquier otra tool responde "GxBrain requiere iniciar sesión con GitHub. Llama a gxbrain_login." La sesión se guarda en el Administrador de credenciales de Windows y es la misma para el chat y la consola.

- `gxbrain_login` — si ya hay sesión devuelve el usuario; si no, devuelve `userCode` y `verificationUri` (https://github.com/login/device). El usuario abre la URL, ingresa el código y autoriza.
- `gxbrain_login_status` — `waiting_for_code`, `logged_in` o `failed`.
- `gxbrain_whoami` — login, nombre, avatar y `validatedOnline`.
- `gxbrain_logout` — cierra la sesión y borra la credencial.

## Patrones / WorkWithPlus (5 tools, solo lectura)

Leen la instancia real de un patrón y sus objetos generados. No aplican el patrón, no abren editores ni modifican la KB. `patternName` por defecto es `WorkWithPlus` (alias `WW+`); acepta cualquier patrón instalado (WorkWith, WorkWithDevices, ...).

### `list_pattern_instances`
Parámetros: `patternName`, `parentType` (Transaction, WebPanel, Procedure...), `nameContains`, `includeCounts` (cantidad de generados, más lento), `maxResults` (default 200). Devuelve instancia, objeto padre, tipo, módulo, versión del patrón y fechas de última actualización/generación.

### `get_pattern_instance`
Parámetros: **`objectName`** (padre, ej. la Transaction, o nombre de la instancia), `objectType`, `patternName`, `format` (`tree` default | `xml`), `path` (sub-árbol, ej. `instance/level/selection`), `maxDepth` (6), `maxNodes` (400), `maxChars` (60000, para xml). Devuelve grillas, filtros, órdenes, acciones y atributos de la instancia. Si la versión guardada de la instancia difiere de la instalada, incluye una advertencia.

### `get_generated_objects_for_instance`
Parámetros: **`objectName`** (padre o instancia), `objectType`, `patternName`, `includeType` (filtra por tipo). Por cada objeto generado: nombre, tipo, módulo, `role`, `roleSource` (`settings` = configuración del patrón en la KB; `heuristic:name-template` = deducido por nombre) y `readableParts` (cada part con la tool que la lee: `get_source_part`, `get_events_part`, `get_variables_part`, `get_form_layout`...).

### `get_instance_for_generated_object`
Parámetros: **`objectName`**, `objectType`. Indica si el objeto fue generado por un patrón y de qué instancia/padre viene, con su rol y sus `readableParts`. Úsala antes de editar un objeto con nombre de generado (WW*, View*, *DS, *GetFilterData...): los cambios en un generado se pierden al re-aplicar el patrón.

### `get_pattern_definition`
Parámetros: `patternName`. Versión del patrón instalado, tipos de objeto padre permitidos y la lista de objetos que genera (rol, tipo, plantilla de nombre).

**Flujo para leer un objeto con patrón aplicado:** `get_instance_for_generated_object` → `get_pattern_instance` del padre (con `path` si solo interesa una parte) → código, variables y formulario del generado con las tools indicadas en `readableParts`.

## Escritura de Parts (8 tools, escriben)

### `set_part_content`
**Reemplaza COMPLETO** el contenido de un Part. No hace append.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `partName` | string | ✓ | SourcePart, RulesPart, EventsPart, ServiceGroupSourcePart, DocumentationPart |
| `content` | string | ✓ | Nuevo contenido completo |

```json
{ "tool": "set_part_content", "parameters": {
  "objectName": "ProcFactura", "objectType": "Procedure", "partName": "SourcePart",
  "content": "For Each\n    Where FacturaFecha = &Fecha\n    &Total = FacturaTotal\nEndFor"
}}
```
Respuesta: `{ objectName, partName, bytesWritten }`.

### `add_event`
Append de un event handler al EventsPart (Transaction, WebPanel, Panel). Predefinidos (sin comillas): `Start`, `Refresh`, `Load`, `After Trn`, `Exit`; cualquier otro nombre se agrega como `Event 'Nombre'`.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | |
| `eventName` | string | ✓ | |
| `eventCode` | string | ✓ | Código del handler |

### `add_rule`
Append de una rule al RulesPart sin borrar las existentes. `objectName` ✓, `objectType`, `rule` ✓.
```json
{ "tool": "add_rule", "parameters": { "objectName": "Cliente", "objectType": "Transaction",
  "rule": "Error('Nombre requerido') if ClienteNombre.IsEmpty();" }}
```

### `add_variable`
Variable **primitiva**, basada en Domain o en Atributo. Para SDT usar `add_sdt_variable`.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | |
| `objectType` | string | — | | Debe tener VariablesPart |
| `variableName` | string | ✓ | | Sin `&`; ≤ límite de atributo de la KB |
| `dataType` | string | — | | VarChar, Numeric, Date, DateTime, Boolean, GUID |
| `length` | integer | — | 0 | Longitud total (Numeric(12,2) → 12) |
| `decimals` | integer | — | 0 | Solo Numeric (Numeric(12,2) → 2) |
| `basedOnDomain` | string | — | | |
| `basedOnAttribute` | string | — | | |
| `description` | string | ✓ | | Qué almacena y su propósito, ≤ 256 |
| `columnTitle` | string | ✓ | | Etiqueta visual corta (ej. 'Precio Final'), no el nombre de la variable |

```json
{ "tool": "add_variable", "parameters": {
  "objectName": "ProcFactura", "objectType": "Procedure", "variableName": "Total",
  "dataType": "Numeric", "length": 12, "decimals": 2,
  "description": "Total de la factura con impuestos", "columnTitle": "Total"
}}
```

### `add_sdt_variable`
Variable basada en SDT. **Nunca usar `add_variable` para SDT.**
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | |
| `variableName` | string | ✓ | Sin `&` |
| `sdtName` | string | ✓ | Simple (`Messages`), sub-tipo (`Messages.Message`), custom (`MiSDT`) o sub-tipo custom (`MiSDT.MiItem`) |
| `isCollection` | boolean | — | `true` si es colección (default false) |
| `sdtModule` | string | — | Módulo del SDT built-in (`GeneXus.Common`); omitir en custom |
| `description` | string | ✓ | ≤ 256 |

Selección: `&Messages` → `sdtName="Messages"`, `isCollection=true`, `sdtModule="GeneXus.Common"`; `&Message` → `sdtName="Messages.Message"`, `isCollection=false`, `sdtModule="GeneXus.Common"`; SDT custom simple/colección → `sdtName="MiSDT"` con `isCollection` false/true.
```json
{ "tool": "add_sdt_variable", "parameters": {
  "objectName": "Home", "objectType": "WebPanel", "variableName": "Messages", "sdtName": "Messages",
  "isCollection": true, "sdtModule": "GeneXus.Common", "description": "Mensajes de error y aviso de la pantalla"
}}
```

### `update_variable`
Modifica una variable existente: tipo, longitud, decimales y/o descripción. Hay que indicar al menos un cambio.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | |
| `variableName` | string | ✓ | Sin `&` |
| `dataType` | string | — | Nuevo tipo; omitir si solo cambia la descripción |
| `description` | string | — | Nueva descripción ≤ 256; omitir si solo cambia el tipo |
| `length` | integer | — | Nueva longitud total |
| `decimals` | integer | — | Decimales (Numeric) |

```json
{ "tool": "update_variable", "parameters": { "objectName": "ProcFactura", "objectType": "Procedure",
  "variableName": "Total", "description": "Total de la factura con impuestos incluidos" }}
```

### `remove_variable`
Quita una variable. `objectName` ✓, `objectType`, `variableName` ✓ (sin `&`).

### `update_object_property`
Actualiza una propiedad del objeto (no toca el código). Comunes: `Description` (≤ 256), `SecurityLevel`, `BusinessComponent` (Transaction), `CallProtocol` (WebPanel/Panel).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | |
| `propertyName` | string | ✓ | |
| `propertyValue` | string | ✓ | Se convierte al tipo correcto |

### `suggest_code_hunks`
Propone cambios puntuales como comentarios atribuidos (uso de agentes autónomos); nunca modifica código activo. `objectName` ✓, `objectType`, `partName` ✓ (SourcePart/RulesPart/EventsPart), `agentName` ✓, `hunks` ✓ (string JSON `[{"op":"insert_after|insert_before|replace|delete","anchor":"texto EXACTO existente","content":"..."}]`; con la part vacía el `anchor` es opcional en insert_*; replace/delete se rechazan).

---

## CRUD de Objetos (4 tools, escriben)

### `create_object`
Crea un objeto en la KB. Transaction crea automáticamente el atributo clave `{name}Id`; SDT crea con un item inicial `Item` VarChar(50); Module se crea bajo el módulo raíz.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | PascalCase, sin espacios; ≤ límite de la KB |
| `objectType` | string | ✓ | Ver tipos |
| `description` | string | ✓ | ≤ 256 (límite de `OBJECT.obj_title`) |

(`temporary` existe pero es de uso interno del DryRun: crea el objeto en memoria con prefijo `GxBTmp_`; no usarlo.)

**Tipos soportados:** Transaction, Procedure, DataProvider, Report, WebPanel, Panel, WorkPanel, SDT, Domain, DataSelector, DataView, URLRewrite, Theme, Menu, ExternalObject, UserControl, Folder, API, Module.
**No soportados:** MasterPage (usar `create_masterpage`), Query, Dashboard, Document, WorkWith, Table, Image, BC (se habilita con `update_object_property` BusinessComponent).
```json
{ "tool": "create_object", "parameters": { "objectName": "Factura", "objectType": "Transaction", "description": "Cabecera de factura" }}
```
Respuesta: `{ objectName, objectType, description, availableParts[] }`.

### `delete_object`
Elimina un objeto. Se guarda antes en la **papelera** y se recupera con `restore_object`. Se ejecuta de inmediato (sin lote).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `confirm` | boolean | ✓ | Debe ser `true`; `false` = error de seguridad |

(`skipRecycleBin` es interno del DryRun; no usarlo.)

### `rename_object`
Renombra un objeto; GeneXus actualiza las referencias. `objectName` ✓, `objectType`, `newObjectName` ✓.

### `move_object_to_folder`
Mueve un objeto a un Module o Folder. `targetFolder` es el **nombre exacto** del Módulo o Folder destino (se busca por nombre; **no** se interpretan rutas tipo `Modulo.SubModulo`, a pesar de lo que sugiere el ejemplo de la descripción del schema). Si no existe responde "Carpeta/módulo '...' no encontrado en la KB.". Maneja Module (`obj.Module`) y Folder (`obj.Parent`).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `targetFolder` | string | ✓ | Nombre del Módulo/Folder destino |

---

## Transaction y tablas (6 tools)

### `get_transaction_attributes`
Atributos de una Transaction/BC: nombre, tipo, longitud, decimales, isPK. `objectName` ✓, `objectType` ✓ (Transaction|BC), `levelIndex` (default 0).
Respuesta: `{ transactionName, levelIndex, levelTable, count, attributes[{ name, dataType, length, decimals, isPK, description }] }`.

### `get_transaction_levels`
Jerarquía de niveles con tabla asociada y cantidad de atributos. `objectName` ✓, `objectType` ✓ (Transaction|BC).
```json
{ "tool": "get_transaction_levels", "parameters": { "objectName": "Factura", "objectType": "Transaction" }}
```
Respuesta: `{ transactionName, levelCount, levels[{ levelIndex, levelName, associatedTable, attributeCount }] }`.

### `add_transaction_attribute` (escribe)
Agrega un atributo a una Transaction/BC. Si el atributo global no existe y se da `dataType`, lo crea. Convención: prefijo con el nombre de la Transaction (`ClienteNombre`). Si coincide con el atributo clave automático `{name}Id` creado por `create_object`, lo actualiza en vez de fallar.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | |
| `objectType` | string | ✓ | | Transaction o BC |
| `attributeName` | string | ✓ | | ≤ `SignificantAttributeNameLength` |
| `dataType` | string | — | | VarChar, Numeric, Date, DateTime, Boolean, GUID (al crear) |
| `length` | integer | — | 0 | |
| `decimals` | integer | — | 0 | Solo Numeric |
| `isPrimaryKey` | boolean | — | false | |
| `isNullable` | boolean | — | false | |
| `description` | string | ✓ | | ≤ 256 |
| `columnTitle` | string | ✓ | | Etiqueta visual corta; solo aplica si el atributo se crea en este llamado |
| `levelIndex` | integer | — | 0 | Nivel destino |

```json
{ "tool": "add_transaction_attribute", "parameters": {
  "objectName": "Cliente", "objectType": "Transaction", "attributeName": "ClienteNombre",
  "dataType": "VarChar", "length": 100, "description": "Nombre completo del cliente", "columnTitle": "Nombre"
}}
```

### `add_transaction_level` (escribe)
Crea un sub-nivel (1:N) con su atributo clave (cabecera Factura + sub-nivel Líneas). El atributo clave se crea si no existe y se da `dataType`.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | |
| `objectType` | string | ✓ | | Transaction o BC |
| `levelName` | string | ✓ | | Nombre del sub-nivel |
| `keyAttributeName` | string | ✓ | | Atributo clave del sub-nivel |
| `dataType` | string | — | Numeric | |
| `length` | integer | — | 4 | |
| `decimals` | integer | — | 0 | |
| `parentLevelIndex` | integer | — | 0 | Nivel padre |
| `description` | string | ✓ | | Descripción del atributo clave, ≤ 256 |

### `remove_transaction_attribute` (escribe)
Saca un atributo de una Transaction/BC. `objectName` ✓, `objectType` ✓, `attributeName` ✓, `deleteGlobal` (default false; si true borra también el atributo global si quedó sin uso).

### `table_manage_index` (list es lectura; create/drop escriben)
Gestión de índices; **list, create y drop están implementados**.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | Transaction, BC o Table |
| `objectType` | string | ✓ | | Transaction, BC o Table |
| `action` | string | ✓ | | `list`, `create`, `drop` |
| `indexName` | string | — | | Requerido en create y drop |
| `columns` | string | — | | Atributos separados por coma (requerido en create) |
| `isUnique` | boolean | — | false | |
| `levelIndex` | integer | — | 0 | Nivel de la Transaction (0 = raíz); ignorado con `objectType=Table`. Sin indicarlo se asume nivel 0, nunca el de un subnivel |

Alternativa para un subnivel: `objectType=Table` con el nombre físico (`levelTable` de `get_transaction_attributes`).
```json
{ "tool": "table_manage_index", "parameters": { "objectName": "Cliente", "objectType": "Transaction", "action": "list" }}
```

---

## SDT / Domain (6 tools)

### `get_sdt_structure`
Estructura completa del SDT. `objectName` ✓. Respuesta: `{ sdtName, itemCount, items[{ name }] }`.

### `get_sdt_items`
Items de primer nivel. `objectName` ✓. Para la jerarquía completa usar `get_sdt_structure`.

### `get_domain_values`
Info de un Domain (tipo base, longitud, descripción). `objectName` ✓. Respuesta: `{ domainName, description, dataType, length }`.

### `add_sdt_item` (escribe)
Agrega un item al nivel raíz del SDT. Tipo primitivo (`dataType`), Domain (`basedOnDomain`) o SDT anidado (`basedOnSdt`): **mutuamente excluyentes**.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | Nombre del SDT |
| `itemName` | string | ✓ | | PascalCase; ≤ límite de atributo |
| `dataType` | string | — | | VarChar, Numeric, Date, DateTime, Boolean, GUID |
| `length` | integer | — | 0 | Solo primitivos |
| `basedOnDomain` | string | — | | |
| `basedOnSdt` | string | — | | SDT anidado (`MiSDT`, `Messages.Message`) |
| `sdtModule` | string | — | | Módulo si el SDT es built-in (`GeneXus.Common`); omitir en custom |
| `isCollection` | boolean | — | false | |
| `description` | string | ✓ | | ≤ 256 |

```json
{ "tool": "add_sdt_item", "parameters": { "objectName": "ClienteSDT", "itemName": "Nombre",
  "dataType": "VarChar", "length": 100, "description": "Nombre del cliente" }}
```

### `add_sdt_level` (escribe)
Sub-nivel (estructura anidada/colección) en un SDT. `objectName` ✓, `levelName` ✓ (PascalCase), `isCollection` (default true), `collectionItemName` (nombre singular del item), `parentLevelName` (si se omite, va a la raíz).

---

## XPZ Tools (5 tools)

### `read_xpz`
Lista los objetos de un XPZ **sin importar ni modificar la KB**. `filePath` ✓ (ruta absoluta). Retorna `{ totalCount, objects: [{Name, Type}] }`.

### `export_objects_xpz`
Exporta objetos a un XPZ (el timestamp `_YYYYMMDD_HHmmss` se agrega al nombre).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `filePath` | string | ✓ | Ruta absoluta del .xpz |
| `objectType` | string | ⚠️ | Tipo o `"*"`. Requerido si no se usa `objectSpecs` |
| `objectNames` | string | ⚠️ | Nombres separados por coma o `"*"`. Requerido si no se usa `objectSpecs` |
| `objectSpecs` | string | ⚠️ | `"Nombre1:Tipo1,Nombre2:Tipo2"`; ignora `objectType`/`objectNames` |
| `groupByType` | boolean | — | Un XPZ por tipo (default false) |
| `onlyStructure` | boolean | — | Solo Transaction/BC: sin código/variables/patterns |
| `excludeParts` | string | — | Parts a excluir de la copia exportada, por coma: SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart. El objeto real no se modifica; se ignora si el tipo no tiene esa Part |

```json
{ "tool": "export_objects_xpz", "parameters": { "objectType": "Transaction", "objectNames": "*", "excludeParts": "WebFormPart", "filePath": "D:\\tmp\\trns.xpz" } }
```
```json
{ "tool": "export_objects_xpz", "parameters": { "objectSpecs": "Cliente:Transaction,BuscarProducto:WebPanel", "filePath": "D:\\tmp\\mixed.xpz" } }
```
Retorna (single): `{ mode:"single", exportedCount, filePath, sizeBytes, onlyStructure }`; (grouped): `{ mode:"groupedByType", groupCount, onlyStructure, files:[{typeName, filePath, count, sizeBytes}] }`.

### `export_refs_xpz`
Objeto raíz + referencias directas (1 nivel, sin transitivas). `objectName` ✓, `objectType`, `direction` ✓ (`calls`/`callers`/`both`), `filePath` ✓, `onlyStructure`. Retorna `{ rootObject, direction, exportedCount, filePath, sizeBytes, onlyStructure }`. Referencias a objetos externos o eliminados se omiten.

### `import_xpz` (escribe)
Importa un XPZ a la KB activa. `filePath` ✓, `overwrite` (default false).

### `open_xpz_objects`
Lee un XPZ y abre en el editor los objetos que ya existen en la KB (no importa). `filePath` ✓. Retorna `{ opened: [{Name, Type}], notFound: [{Name, Type}] }`.

---

## Papelera de Reciclaje (3 tools)

Al usar `delete_object`, el objeto se guarda en la papelera antes de eliminarse y puede restaurarse con `restore_object`.

### `list_recycle_bin`
Lista los objetos eliminados no restaurados, por fecha. Sin parámetros. Retorna `{ count, items: [{Id, ObjectName, ObjectType, deletedAt}] }`.

### `restore_object` (escribe, inmediato)
Restaura la versión más reciente desde la papelera; si el objeto ya existe lo sobreescribe. `objectName` ✓, `objectType` ✓.

### `empty_recycle_bin` (escribe)
Vacía la papelera. **Irreversible.** `confirm` ✓ (debe ser `true`). Pedir confirmación explícita al usuario antes.

---

## Historial y memoria (6 tools, lectura)

| Tool | Parámetros | Descripción |
|---|---|---|
| `get_object_history` | `objectName` ✓, `objectType`, `max_results` (20) | Historial nativo de cambios de GeneXus (quién, cuándo, operación; requiere historial habilitado en la KB) con `versionId` |
| `get_object_version` | `objectName` ✓, `objectType`, `versionId` ✓ (integer, EntityVersionId de `get_object_history`) | Contenido de una versión específica |
| `get_recent_history` | `count` (máx. 20, default 5) | Últimas interacciones de la sesión actual, de más reciente a más antigua |
| `search_history` | `query` ✓, `max_results` (5) | Full-Text Search en el historial de conversación de la sesión actual |
| `get_usage_stats` | `scope` (`session` default / `kb`) | Uso del LLM: prompts, tokens, costo USD y ciclos de corrección promedio |

---

## Documentación (2 tools, lectura)

| Tool | Parámetros | Descripción |
|---|---|---|
| `generate_kb_documentation` | `scope` ✓ (`single_object`/`full_kb`), `objectName`, `objectType`, `maxObjects`, `view` | Extrae metadata estructurada (parts, reglas, eventos, variables, relaciones) de un objeto o de toda la KB (solo la solución del usuario + framework usado). Para el reporte completo usa `generate_kb_report`; no recorrer la KB a mano |
| `save_kb_documentation` | `reportType` ✓ (`tecnico`/`funcional`), `markdown` ✓, `mode` (`create`/`append`), `isFinal` (default true) | Guarda el `.md` en `web/GxBrain/docs/Reporte-{fecha}/`; `isFinal=true` genera además visor HTML y SVG. Reportes largos: primera parte `create`+`isFinal=false`, siguientes `append`, última `append`+`isFinal=true` |

---

## UI, ExternalObject, Menu, Theme (9 tools, escriben)

| Tool | Obligatorios | Opcionales | Descripción |
|---|---|---|---|
| `set_webform_content` | `objectName`, `content` | `objectType` (WebPanel, WorkWith, Panel, MasterPage) | Reemplaza el WebForm (GxMultiForm XML) |
| `set_usercontrol_source` | `objectName` | `screenTemplate` (HTML/handlebars), `propertiesXml` | Screen Template y Properties de un UserControl |
| `add_external_method` | `objectName` (ExternalObject), `methodName` | `returnType` (default VarChar), `length`, `isCollection`, `description` (≤256), `externalType` | Agrega un método al ExternalObject (se edita por `EXOStructurePart`) |
| `add_menu_option` | `objectName` (Menu), `description` | `targetObject`, `targetType`, `callType` (`Call`/`Submit`) | Opción de menú |
| `add_dataselector_condition` | `objectName`, `condition` | `definedByAttribute` | Condición en un DataSelector (ej. `Atributo > 0`) |
| `add_urlrewrite_rule` | `objectName`, `friendlyName`, `targetObject` | | Regla de URL amigable |
| `add_theme_color` | `objectName`, `colorName`, `colorHex` | | Color de paleta (`#0078D7`) |
| `add_theme_style` | `objectName`, `css` | | Estilo CSS en un Theme |

---

## Diseño / Design System (13 tools)

Lectura: `list_designs`, `list_dsos`, `list_controls` (sin parámetros); `describe_design(name ✓)`, `dump_dso(name ✓)`, `describe_control(controlName ✓)`, `get_design_class(name ✓, className ✓)`.
Escritura:
| Tool | Obligatorios | Opcionales | Descripción |
|---|---|---|---|
| `create_design` | `name`, `tokensJson` | `source`, `baseLibrary` | Crea un Design System Object (DSO) |
| `apply_design` | | `dsoName` (DSO_GxBrain), `masterName` | Activa el DSO y la master por defecto |
| `create_home` | | `homeName`, `dsoName`, `masterName`, `title`, `cards`, `tableRows` | WebPanel Home/dashboard |
| `create_masterpage` | | `xpzPath`, `brand` | MasterPage desde plantilla (tipo no creable con `create_object`) |
| `import_template` | `url` | `dsoName`, `analyzeOnly` | Importa una plantilla web como DSO + objetos; `analyzeOnly=true` solo analiza |
| `cleanup_design` | | `includeMaster` | Limpia lo generado por una importación |

---

## Otras escrituras

### `create_datastore` (escribe)
Crea/actualiza un Data Store **MySQL** en el environment activo (DBMS fijo en MySQL). `name`, `serverName`, `databaseName`, `userId`, `userPassword` ✓; `port`, `mysqlVersion` (4x, 5.0, 5.7, 8; default 8), `generateComments` (default true).

---

## Resumen de estado

| Tool | Estado | Nota |
|---|---|---|
| `list_open_objects` | ✅ | Usa `OpenedDocuments()` |
| `move_object_to_folder` | ✅ | Por nombre exacto de Module/Folder; sin rutas |
| `table_manage_index` | ✅ | list/create/drop con `levelIndex` |
| `delete_object` | ✅ | A la papelera; restaurable con `restore_object` |
| Query | — | Sin parts editables |
| WorkWithPlus | ✗ | No soportado |


---

# Variables en GeneXus

## Sintaxis
~~~
&nombre (Tipo)[(longitud, decimales)]
~~~

Prefijo `&` obligatorio.

## Tipos basicos
~~~
&nombre (Character(100))
&total (Numeric)(12,2)
&activo (Boolean)
&fecha (Date)
~~~

## Collections
~~~
&resultados (Collection of ClienteDto)
&dto (ClienteDto)
~~~

## Tipos nativos GeneXus.Common
~~~
&Message  (Messages.Message, GeneXus.Common)
&Messages (Messages, GeneXus.Common)
~~~

### Patron Messages
~~~
&Message = new()
&Message.Id = !"ERROR_001"
&Message.Type = MessageTypes.Error
&Message.Description = "Descripcion del mensaje"
&Messages.Add(&Message)
~~~
Orden obligatorio: `new()` → `Id` → `Type` → `Description` → `Add()`. Add() va ULTIMO.

## Tipos GAM
~~~
&GAMError   (GeneXus.SD.AccessManager.Error)
&GAMSession (GeneXus.SD.AccessManager.Session)
&GAMUser    (GeneXus.SD.AccessManager.User)
~~~

## Variables estandar

### Para todos los objetos (obligatorias)
- `Pgmname [ DataType = 'Character(128)' ]`: Nombre activo del programa
- `Pgmdesc [ DataType = 'Character(256)' ]`: Descripcion activa del programa

### Runtime (opcionales)
- `Today [ DataType = 'Date' ]`: Fecha actual del sistema
- `Time [ DataType = 'Character(8)' ]`: Hora capturada al iniciar

### Transaction (contexto)
- `Mode [ DataType = 'Character(3)' ]`: Modo de ejecucion
  - `TrnMode.Insert` ('INS')
  - `TrnMode.Update` ('UPD')
  - `TrnMode.Delete` ('DLT')
  - `TrnMode.Display` ('DSP')

### API (contexto)
- `RestMethod [ DataType = 'HttpMethod, GeneXus' ]`: Metodo HTTP
- `RestCode [ DataType = 'Numeric(3.0)' ]`: HTTP status code
- `RestServiceName [ DataType = 'Character(128)' ]`: Nombre del servicio REST

### Procedure (contexto)
- `Msg [ DataType = 'Character(70)' ]`: Mensaje de salida estandar

### Error_Handler (subrutina)
Cuando se aplica la regla `Error_Handler`:
- `Err [ DataType = 'Numeric(3.0)' ]`: Codigo de error interno
- `ErrMsg [ DataType = 'Character(255)' ]`: Mensaje de error interno
- `GxDBErr [ DataType = 'Numeric(5.0)' ]`: Codigo de error DBMS nativo
- `GxDBTxt [ DataType = 'Character(255)' ]`: Mensaje de error DBMS nativo
- `GxDbSqlState [ DataType = 'Character(5)' ]`: SQL state nativo
- `GxOper [ DataType = 'Character(30)' ]`: Operacion actual ('Declare','Fetch','Insert','Update','Delete')
- `GxErrTbl [ DataType = 'Character(30)' ]`: Tabla involucrada
- `GxErrOpt [ DataType = 'Numeric(1.0)' ]`: Accion post-error (0=Continue,1=Retry,2=Cancel,3=Default)

## Constraints
- Solo incluir variables opcionales cuando se usen explicitamente
- Solo incluir `Error_Handler` variables cuando la regla este definida
- Solo incluir REST variables para `API` objects
- Usar `Messages` para colecciones, nunca en operaciones aritmeticas
- `&Message` requiere `&Messages` declarado para poder usar `Add()`

## Referencias
- Fuente: `genexuslabs/genexus-skills/nexa/references/common-standard-variables.md`
- GAM: `genexus-gam-webpanel.md`
- Messages: `genexus-messages.md`



---

# Gestión de Mensajes en GeneXus 18

## ¿Qué es un Message?

El tipo `Messages.Message` del namespace `GeneXus.Common` almacena información, advertencias o errores. Se maneja como colección de tipo `Messages, GeneXus.Common`.

## Declaración de variables

```
&Messages (Messages, GeneXus.Common)
&Message  (Messages.Message, GeneXus.Common)
```

## Estructura de Messages.Message

| Propiedad | Tipo | Descripción |
|-----------|------|-------------|
| `Id` | VarChar(128) | Identificador único (prefijo `!` = non-translatable) |
| `Type` | MessageTypes, GeneXus.Common | Error, Warning, Info, Debug |
| `Description` | VarChar(256) | Texto descriptivo |

## Manejo programático

```geneexus
&Message = new()
&Message.Id = !"ERROR_001"
&Message.Description = "Descripción del error"
&Message.Type = MessageTypes.Error
&Messages.Add(&Message)
```

## Verificación de Success

```geneexus
&cliente.Save()
If &cliente.Success()
    Commit
Else
    For each &msg in &cliente.GetMessages()
        msg = &msg.Description
    EndFor
    Rollback
EndIf
```

## Buenas prácticas
- Verificar `Success()` antes de hacer Commit
- Limpiar `&Messages.Clear()` antes de nuevo bloque
- Usar `new()` antes de cada `Add()`

## Referencias
- Skill TDD: `skills-templates/skills/message_standard.md`
- Fuente oficial: `nexa/references/common-collections.md` (genexuslabs/genexus-skills)



---

# Sintaxis y Palabras Clave de GeneXus

## Estructura de declaraciones

### Atributos
```geneexus
Attribute <nombre> [(<length>)] [(<decimals>)]
  [<domain>]
  [<datatype>] // String, Numeric, Date, Boolean, DateTime
  [<values>]  // Values: Valor1, Valor2, Valor3
```

### Variables
```geneexus
Variables
  v_nombre
  v_contador (Numeric)
  v_fecha (Date)
  v_colección (Collection of <SDT>)
```

### Colecciones
```geneexus
// Declaración
v_resultados (Collection of ClienteDto)

// Inicialización
&v_resultados = new()

// Agregar elementos
&v_resultados.add(&item)

// Iterar
For each &item in &v_resultados
  // Procesar
EndFor

// Filtrar (en la búsqueda)
For each Cliente where estado = 'Activo'
  // Procesar
EndFor

// Limpio
&v_resultados.clear()
```

## Tipos de datos

| Tipo | Ejemplo | Rango |
|------|---------|-------|
| String | `'texto'` | Hasta 10000 caracteres |
| Numeric | `123.45` | Depende de decimales |
| Date | `2025-05-09` | yyyy-mm-dd |
| DateTime | `2025-05-09 15:30:00` | Fecha + hora |
| Boolean | `true`, `false` | Lógico |
| File | `&archivo` | Manejo de archivos |

## Condicionales

```geneexus
If <condición>
  // Código
Else
  // Código alternativo
EndIf

If <cond1>
  // Código
Else If <cond2>
  // Código
Else
  // Código
EndIf

// Operadores
= (igual)
<> (distinto)
< (menor)
> (mayor)
<= (menor igual)
>= (mayor igual)
and (y lógico)
or (o lógico)
not (negación)
like (expresión regular)
in (pertenencia)
```

## Ciclos

```geneexus
// For - iteración controlada
For &i = 1 To 10
  msg = &i
EndFor

// While - iteración condicional
While &contador < 100
  &contador = &contador + 1
EndWhile

// For Each - iteración sobre colecciones o BD
For each Cliente where estado = 'Activo'
  // Procesar cada cliente
EndFor

For each &item in &colección
  // Procesar cada item
EndFor

// Do - iteración At Least Once
Do
  &contador = &contador + 1
While &contador < 100
```

## Funciones de string

```geneexus
strlen(&texto)              // Longitud
substr(&texto, 1, 5)        // Subcadena
trim(&texto)                // Eliminar espacios
upper(&texto)               // Mayúsculas
lower(&texto)               // Minúsculas
ltrim(&texto)               // Trim izquierda
rtrim(&texto)               // Trim derecha
instr(&texto, 'buscar')     // Posición
replace(&texto, 'a', 'b')   // Reemplazar
concat(&t1, &t2, &t3)       // Concatenar (también &t1 + &t2)
```

## Funciones de fecha

```geneexus
today()                     // Fecha actual
now()                       // Fecha y hora actual
adddays(&fecha, 5)          // Sumar días
addmonths(&fecha, 3)        // Sumar meses
addyears(&fecha, 1)         // Sumar años
datediff(&fecha1, &fecha2)  // Diferencia en días
year(&fecha)                // Extraer año
month(&fecha)               // Extraer mes
day(&fecha)                 // Extraer día
```

## Funciones de negocio

```geneexus
// Verificar existencia
If There is Cliente where Id = &id
  // Existe
EndIf

If not There is Cliente where Email = &email
  // No existe
EndIf

// Contar registros
count(Cliente)              // Contar todos
count(Cliente where estado = 'Activo')  // Con criterio

// Valores agregados
sum(Venta.monto where fecha >= &fecha)
avg(Venta.monto)
max(Venta.monto)
min(Venta.monto)
```

## Control de flujo

```geneexus
Return              // Salir del objeto/procedure
Break               // Salir del ciclo
Continue            // Ir a siguiente iteración
Exit                // Salir del ciclo actual (como Break)

Stop                // Detener ejecución y mostrar validación
Retry               // Reintentar la operación

Commit              // Confirmar transacción
Rollback            // Deshacer cambios
```

## Mensajes y logs

```geneexus
msg = 'Texto del mensaje'           // Mostrar mensaje
msg.error = 'Error'                 // Mostrar error
msg.warning = 'Advertencia'         // Mostrar advertencia
msg.info = 'Información'            // Mostrar info

// Logs (En backend)
// Los logs se envían a la consola del servidor
log.info('Información')
log.error('Error')
log.debug('Debug')
```

## Tipos de Rules

```geneexus
Rule 'NombreRegla'
  When <condición>
    msg = 'Mensaje de validación'
    stop  // Opcional - detiene si falla

// Multiple Rules con mismo nombre se ejecutan todas
Rule 'ValidarRequerido'
  When &campo1 is null
    msg = 'Campo1 requerido'

Rule 'ValidarRequerido'
  When &campo2 is null
    msg = 'Campo2 requerido'
```

## Llamadas entre objetos

```geneexus
// Llamar un Procedure
Call 'NombreProcedure'
Call 'NombreProcedure' receiving &param1 returning &resultado

// Llamar con múltiples parámetros
Call 'NombreProcedure' receiving &p1, &p2, &p3 returning &r1, &r2

// Llamar WebPanel/Transaction
Call 'NombreObjeto'
Call 'NombreObjeto' receiving &param1, &param2

// Navegar a otro objeto (desde WebPanel)
Link = 'NombreObjeto'
Link = 'NombreObjeto' passing &param1, &param2
```

## Excepciones

```geneexus
Try
  // Código que podría fallar
  &resultado = 1 / 0
Catch ex
  msg = 'Error: ' + ex.message
EndTry

// Con Finally
Try
  // Código
Catch ex
  msg = ex.message
Finally
  // Siempre se ejecuta
EndTry
```

## Operadores especiales

```geneexus
&var ?= 'valor'             // Asignar si es null (Elvis operator)
&var ++                     // Incrementar
&var --                     // Decrementar
&var += 5                   // Sumar y asignar
&var -= 3                   // Restar y asignar
&var *= 2                   // Multiplicar y asignar
&var /= 4                   // Dividir y asignar
```

## JSON y SDT (Structured Data Type)

```geneexus
// Crear SDT
SDT ClienteDto
  Propiedades
    Id
    Nombre
    Email

// Usar SDT
Variables
  &cliente (ClienteDto)
  &clientes (Collection of ClienteDto)

// Asignar propiedades
&cliente.Id = 1
&cliente.Nombre = 'Juan'
&cliente.Email = 'juan@example.com'

// Convertir a JSON
&json = &cliente.toJson()

// Convertir desde JSON
&cliente = ClienteDto.FromJson(&jsonString)
```

---

## Data Retrieval

### Load() - Cargar registro por clave primaria

```geneexus
// Load simple - Business Component
&Entity.Key = &EntityKey

If &Entity.Load()
    &Name = &Entity.Name
    &Status = &Entity.Status
    &Result.Success = True
Else
    &Result.Success = False
    &Result.Message = 'Registro no encontrado'
EndIf
```

### Find() - Buscar primer registro

```geneexus
// Find con Where - buscar primer registro que coincida
&Entity.Status = 'Active'

If &Entity.Find()
    &Result.Id = &Entity.Id
    &Result.Name = &Entity.Name
    &Result.Success = True
Else
    &Result.Success = False
    &Result.Message = 'No se encontraron registros'
EndIf
```

```geneexus
// Find con orden específico
&Entity.Status = 'Pending'

If &Entity.Find(Order Priority Desc)
    &Result.HighestAmount = &Entity.Amount
    &Result.Success = True
Else
    &Result.Success = False
EndIf
```

### Where Clause - Filtrar datos

```geneexus
// Where con múltiples condiciones
&Collection = new()

For each Entity
    Where Status = 'Active' or Status = 'Pending'
    Where Amount >= 500
    Where CreatedDate >= &StartDate
    Where Category in ('A', 'B', 'C')

    Order CreatedDate Desc

    &Dto.Id = Entity.Id
    &Dto.Name = Entity.Name
    &Dto.Amount = Entity.Amount

    &Collection.Add(&Dto)
EndFor

&Result.Count = &Collection.Count
&Result.Items = &Collection
```

### Order Clause - Ordenar resultados

```geneexus
// Order ascendente (por defecto)
For each Entity
    Order Amount

    msg = Entity.Name + ': ' + Entity.Amount
EndFor

// Order descendente
For each Entity
    Order Amount Desc

    msg = Entity.Name + ': ' + Entity.Amount
EndFor

// Order múltiple
For each Entity
    Order Category, Amount Desc

    msg = Entity.Category + ': ' + Entity.Amount
EndFor
```

### Unique Clause - Agrupar registros

```geneexus
// Unique - agrupar por categoría
&Collection = new()

For each Entity
    Where CreatedDate >= &StartDate
    Order Category
    Unique Category

    &CategoryCount = Count()
    &CategoryTotal = Sum(Amount)

    &Group.Category = Category
    &Group.RecordCount = &CategoryCount
    &Group.TotalAmount = &CategoryTotal

    &Collection.Add(&Group)
EndFor

&Result.Groups = &Collection
&Result.GroupCount = &Collection.Count
```

### When Clause - Condición de salida (GeneXus 18+)

```geneexus
// When - procesar hasta que se cumple condición
&FoundHighValue = False

For each Entity
    Where Status = 'Active'
    Order Amount Desc
    When Amount > 5000

    &FoundHighValue = True
    &HighestAmount = Amount

    Exit For

    When None
        &FoundHighValue = False
        &Message = 'No se encontraron montos > 5000'
EndFor

&Result.Found = &FoundHighValue
&Result.HighestAmount = &HighestAmount
```

```geneexus
// When con múltiples condiciones de clasificación
For each Entity
    Where Status <> ''
    Order CreatedDate Desc

    &ProcessedCount += 1

    When Amount > 10000
        &HighValueCount += 1

    When Amount > 1000 and Amount <= 10000
        &MediumValueCount += 1

    When Amount <= 1000
        &LowValueCount += 1
EndFor

&Result.Total = &ProcessedCount
&Result.HighValue = &HighValueCount
&Result.MediumValue = &MediumValueCount
&Result.LowValue = &LowValueCount
```

---

## Combinación de Control Structures con Data Retrieval

### Ejemplo Complejo: Reporte Multi-Nivel

```geneexus
// Reporte multi-nivel combinando For Each, Unique, Do Case, y colecciones

&ReportData = new()
&GrandTotal = 0

For each Entity
    Where Status = 'Active'
    Where CreatedDate >= &StartDate
    Where CreatedDate <= &EndDate
    Order Category, Amount Desc
    Unique Category

    &Category = Category

    Do Case &Category
        Case 'Premium'
            &Weight = 2.0
        Case 'Standard'
            &Weight = 1.5
        Case Else
            &Weight = 1.0
    EndCase

    &CategoryTotal = Sum(Amount)
    &CategoryCount = Count()
    &CategoryAvg = Avg(Amount)

    &WeightedTotal = &CategoryTotal * &Weight

    If &CategoryCount > 0 and &CategoryAvg > 100
        &CategoryRow.Category = &Category
        &CategoryRow.Total = &CategoryTotal
        &CategoryRow.Count = &CategoryCount
        &CategoryRow.Average = &CategoryAvg
        &CategoryRow.Weighted = &WeightedTotal
        &CategoryRow.Valid = True

        &ReportData.Add(&CategoryRow)
    EndIf
EndFor

// Iterar colección de resultados
For each &Item in &ReportData
    &GrandTotal += &Item.Weighted
EndFor

&Result.ReportItems = &ReportData
&Result.ItemCount = &ReportData.Count
&Result.GrandTotal = &GrandTotal
&Result.Success = True
```

### Ejemplo: Validación Condicional en Loop

```geneexus
// Validación y procesamiento condicional de registros

&ErrorCollection = new()
&ValidCount = 0

For each Entity
    Where Status = 'Pending'
    Order CreatedDate

    &IsValid = True
    &Errors = ''

    If Amount <= 0
        &IsValid = False
        &Errors = &Errors + 'Monto inválido. '
    EndIf

    If Name = ''
        &IsValid = False
        &Errors = &Errors + 'Nombre requerido. '
    EndIf

    If ExpiryDate < today()
        &IsValid = False
        &Errors = &Errors + 'Registro expirado. '
    EndIf

    If &IsValid
        &ValidCount += 1
        Status = 'Approved'
    Else
        &ErrorRow.RecordId = Id
        &ErrorRow.Errors = &Errors
        &ErrorCollection.Add(&ErrorRow)
    EndIf
EndFor

&Result.ValidRecords = &ValidCount
&Result.InvalidCount = &ErrorCollection.Count
&Result.Errors = &ErrorCollection
```

---

## Patrones de Data Retrieval Eficientes

### Limitación de Resultados (Paginación)

```geneexus
// Paginación manual con Exit For
&StartRow = (&PageNumber - 1) * &PageSize + 1
&EndRow = &StartRow + &PageSize - 1
&CurrentRow = 0

For each Entity
    Where Status = 'Active'
    Order CreatedDate Desc

    &CurrentRow += 1

    If &CurrentRow >= &StartRow and &CurrentRow <= &EndRow
        &Dto.Id = Entity.Id
        &Dto.Name = Entity.Name
        &Dto.Amount = Entity.Amount
        &Result.Items.Add(&Dto)
    EndIf

    If &CurrentRow > &EndRow
        Exit For
    EndIf
EndFor

&Result.PageNumber = &PageNumber
&Result.PageSize = &PageSize
```

### Early Exit Optimization

```geneexus
// Early exit - buscar primera coincidencia y salir
&Found = False

For each Entity
    Where Status = 'Active'
    Order Priority Desc

    If Name = &SearchName and Amount >= &MinAmount
        &Dto.Id = Entity.Id
        &Dto.Name = Entity.Name
        &Dto.Amount = Entity.Amount
        &Result.Data = &Dto.ToJson()
        &Found = True

        Exit For
    EndIf
EndFor

&Result.Found = &Found
```



---

# GeneXus Best Practices

## 1. Arquitectura y Organización

### Patrón de capas recomendado

```
UI Layer (WebPanels, WebComponents)
    ↓
Business Logic Layer (Procedures)
    ↓
Data Layer (Transactions)
    ↓
Database
```

**Beneficios:**
- Fácil mantenimiento
- Reutilización de código
- Testing simplificado
- Escalabilidad

**Ejemplo:**
```geneexus
// ❌ MAL: Lógica en WebPanel
WebPanel ClienteSearch
  Events
    Search
      For each Cliente where Nombre like &buscar
        // 50 líneas de lógica aquí
      EndFor

// ✓ BIEN: Lógica separada en Procedure
WebPanel ClienteSearch
  Events
    Search
      Call 'BuscarClientes' receiving &buscar returning &resultados

Procedure BuscarClientes
  Parm in:pBuscar
  Parm out:oResultados (Collection of ClienteDto)
  
  Code
    &oResultados = new()
    For each Cliente where Nombre like &pBuscar
      // Lógica aquí
    EndFor
```

### Arquitectura de 4 Capas (API-First)

```
┌─────────────────────────────────────────────┐
│  Capa 1: API (Interface)                    │
│  - REST Services                            │
│  - OpenAPI 3.0                              │
│  - Seguridad (GAM)                          │
│  - Validación HTTP                          │
└──────────────────┬──────────────────────────┘
                   │
┌──────────────────▼──────────────────────────┐
│  Capa 2: Procedure / BC (Logic)             │
│  - Business Component                       │
│  - Procedures (lógica compleja)             │
│  - Rules y Validación                       │
│  - Orquestación de datos                    │
└──────────────────┬──────────────────────────┘
                   │
┌──────────────────▼──────────────────────────┐
│  Capa 3: DataProvider (Data Access)         │
│  - Acceso a tablas                          │
│  - Transforms (joins)                       │
│  - Agregaciones                             │
│  - Cache de consultas                       │
└──────────────────┬──────────────────────────┘
                   │
┌──────────────────▼──────────────────────────┐
│  Capa 4: Panel (UI)                         │
│  - Interfaces visuales                      │
│  - Web Components                           │
│  - Binding a datos                          │
└─────────────────────────────────────────────┘
```

**Capa 1: API - REST Service**

```geneexus
Procedure GetClienteDetails
  Parm in:pClienteId (Numeric)
  Parm out:oResultado (SDT_APIResponse)

  Code
    &clienteBC = ObtenerClienteLogic(&pClienteId)
    If &clienteBC.Success()
      &httpStatus = 200
      &oResultado.Value = &clienteBC.ToJson()
    Else
      &httpStatus = 404
      &oResultado.Errors = &clienteBC.GetMessages()
    EndIf
    &oResultado.Success = &clienteBC.Success()
```

**Responsabilidades:**
- ✓ Validar parámetros HTTP
- ✓ Aplicar seguridad
- ✓ Traducir DTOs
- ✓ Retornar códigos HTTP
- ✗ NO hacer lógica de negocio

---

**Capa 2: BC / Procedure - Business Logic**

```geneexus
Procedure ObtenerClienteLogic
  Parm in:pClienteId (Numeric)
  Parm out:oClienteBC

  Code
    &clienteBC.Load(&pClienteId)
    If not &clienteBC.Success()
      Return
    EndIf

    // Lógica de negocio
    If &clienteBC.TotalMonto > 10000
      &clienteBC.AltoValorFlag = true
      &clienteBC.RevisionRequerida = true
    EndIf

    // Llamar a Capa 3 para datos adicionales
    Call 'ObtenerCantidadRelacionada' receiving &pClienteId returning &clienteBC.CantidadRelacionada
```

**Responsabilidades:**
- ✓ Ejecutar reglas de negocio
- ✓ Orquestar múltiples operaciones
- ✓ Validar lógica compleja
- ✓ Llamar a DataProviders
- ✗ NO acceder directo a BD
- ✗ NO hacer transformaciones de datos (eso es en Capa 3)

---

**Capa 3: DataProvider - Data Access**

```geneexus
// Procedure con acceso a datos (DataProvider)
Procedure ObtenerCantidadRelacionada
  Parm in:pClienteId (Numeric)
  Parm out:oCantidad (Numeric)

  Code
    &oCantidad = Count(Pedido where Pedido.ClienteId = &pClienteId)

Procedure ObtenerClientesPorCategoria
  Parm in:pCategoria
  Parm out:oResultados (Collection of ClienteDto)

  Code
    &oResultados = new()
    For each Cliente where Categoria = &pCategoria
      Order Cliente.Nombre
      &dto.Id = ClienteId
      &dto.Nombre = ClienteNombre
      &dto.Monto = TotalMonto
      &oResultados.Add(&dto)
    EndFor
```

**Responsabilidades:**
- ✓ Acceder a base de datos
- ✓ Ejecutar transformaciones
- ✓ Hacer agregaciones
- ✓ Retornar DTOs/SDTs
- ✗ NO ejecutar lógica de negocio
- ✗ NO hacer validaciones

---

**Capa 4: Panel - User Interface**

```geneexus
WebPanel ClienteDetalle
  Private Section
    Variables
      v_clienteId (Numeric)
      v_clienteData (SDT_Cliente)

  Events
    Start
      &v_clienteData = new()

    LoadEntity
      Call 'GetClienteDetails' receiving &v_clienteId returning &respuesta
      If &respuesta.Success
        &v_clienteData = &respuesta.Value
        Refresh()
      Else
        msg(&respuesta.Errors.ToMessage())
      EndIf
```

**Responsabilidades:**
- ✓ Mostrar datos en UI
- ✓ Capturar eventos del usuario
- ✓ Llamar a Capa 1 (API)
- ✓ Refrescar visualización
- ✗ NO hacer lógica de negocio
- ✗ NO acceder a BD

---

## 2. Nombres y Nomenclatura

### Convención de nombres

```geneexus
// Objetos - PascalCase
WebPanel ClienteSearch
Transaction Cliente
Procedure ValidarEmail
WebComponent DatePickerCustom

// Variables - &v_ prefix para locales
Variables
  v_contador
  v_resultado
  v_isValid

// Atributos - PascalCase
Attributes
  Nombre
  Email
  FechaCreación

// Parámetros - &p prefix
Parm in:pClienteId
Parm out:oMensaje
Parm inout:ioContador
```

### Nombres descriptivos

```geneexus
// ❌ Malo
v_a, v_x, v_temp
atrib1, atrib2
pVal, pRes

// ✓ Bueno
v_clienteTotal, v_totalVentas, v_esValido
Cliente, ClienteNombre, TotalMonto
pClienteId, pDesdeHoy, oResultados
```

## 3. Validación de datos

### Validación en Transaction

```geneexus
Transaction Pedido
  TotalMonto (Numeric)
  
  Rules
    Rule 'ValidarMontoPositivo'
      When &TotalMonto <= 0
        msg = 'Monto debe ser mayor a 0'
    
    Rule 'ValidarMontoRazonable'
      When &TotalMonto > 1000000
        msg = 'Monto parece demasiado alto. Verifique'
```

### Validación en Procedure

```geneexus
Procedure CalcularDescuento
  Parm in:pMonto (Numeric)
  Parm out:oDescuento (Numeric)
  Parm out:oError Boolean
  
  Code
    &oError = false
    
    If &pMonto is null or &pMonto <= 0
      &oError = true
      Return
    EndIf
    
    If &pMonto > 1000
      &oDescuento = &pMonto * 0.15
    Else If &pMonto > 500
      &oDescuento = &pMonto * 0.10
    Else
      &oDescuento = &pMonto * 0.05
    EndIf
```

### Validación en WebPanel

```geneexus
WebPanel ContactoForm
  Events
    Accept
      Call 'ValidarFormulario' receiving 
        &nombre, &email, &mensaje returning &esValido
      
      If &esValido
        Call 'EnviarContacto' receiving &nombre, &email, &mensaje
      EndIf
```

## 4. Manejo de errores

### Try-Catch en Procedures

```geneexus
Procedure ConsultarAPIExterna
  Parm in:pEndpoint
  Parm out:oRespuesta
  Parm out:oError Boolean
  
  Code
    Try
      // Código que podría fallar
      &http = HTTPClient.New()
      &response = &http.Get(&pEndpoint)
      &oRespuesta = &response.Body
      &oError = false
      
    Catch ex
      // Manejar error sin romper la aplicación
      log.error('Error en API: ' + ex.Message)
      &oRespuesta = ''
      &oError = true
      
    Finally
      // Siempre se ejecuta (limpiar recursos)
      &http = null
    EndTry
```

### Stop en validaciones

```geneexus
Trigger BeforeInsert
  Code
    If not There is Cliente where Id = &ClienteId
      msg = 'Cliente no existe'
      stop  // Detiene la inserción
    EndIf
```

## 5. Performance

### Índices eficientes

```geneexus
Transaction Venta
  Id *
  ClienteId *
  FechaVenta (Date)
  TotalMonto (Numeric)
  
  // ✓ Índices en campos frecuentemente buscados
  Index idx_cliente (ClienteId)
  Index idx_fecha (FechaVenta)
  Index idx_cliente_fecha (ClienteId, FechaVenta)
```

### Evitar consultas N+1

```geneexus
// ❌ MAL: Consulta ineficiente
For each Cliente
  For each Venta where ClienteId = &Cliente.Id  // N+1
    // Procesar
  EndFor
EndFor

// ✓ BIEN: Consulta única con join implícito
For each Venta where ClienteId exists and 
              Venta.ClienteId = Cliente.Id
  // Procesar
EndFor

// O mejor aún, usar Procedure con lógica optimizada
Call 'ObtenerVentasConClientes' returning &resultados
```

### Paginación en tablas grandes

```geneexus
WebPanel ClienteListado
  Private Section
    Variables
      v_página (Numeric) = 1
      v_tamaño (Numeric) = 50
      v_resultados (Collection of ClienteDto)
  
  Events
    Start
      Call 'ObtenerClientesPaginados' receiving 
        &v_página, &v_tamaño returning &v_resultados
    
    NextPage
      &v_página = &v_página + 1
      Call 'ObtenerClientesPaginados' receiving 
        &v_página, &v_tamaño returning &v_resultados
```

## 6. Seguridad

### Validar entrada del usuario

```geneexus
// ❌ NUNCA confíes directamente en entrada
For each Cliente where Nombre = &userInput

// ✓ Validar primero
Procedure ValidarYBuscarCliente
  Parm in:pNombre
  Parm out:oClientes (Collection)
  
  Code
    If &pNombre is null or strlen(&pNombre) = 0
      Return
    EndIf
    
    If strlen(&pNombre) > 100
      Return  // Rechazar entrada sospechosa
    EndIf
    
    // Ahora buscar con entrada validada
    For each Cliente where Nombre like &pNombre
      &oClientes.add(...)
    EndFor
```

### No exponer información sensible

```geneexus
// ❌ MAL: Exponer contraseña en respuesta
Procedure ObtenerUsuario
  Parm out:oUsuario (UsuarioDto)
  Code
    &oUsuario.Password = &usuario.Password  // ¡NUNCA!

// ✓ BIEN: Solo datos necesarios
Procedure ObtenerUsuario
  Parm out:oUsuario (UsuarioDto)
  Code
    &oUsuario.Id = &usuario.Id
    &oUsuario.Nombre = &usuario.Nombre
    &oUsuario.Email = &usuario.Email
    // Password NO se incluye
```

## 7. Documentación

### Documentar Procedures

```geneexus
/// Procedure: ValidarEmail
/// Purpose: Valida formato de email
/// Author: Juan Pérez
/// Date: 2025-05-09
/// 
/// Parameters:
///   - pEmail (String): Email a validar
/// Returns:
///   - oEsValido (Boolean): True si es válido
///   - oMensaje (String): Mensaje de error si aplica
///
/// Example:
///   Call 'ValidarEmail' receiving 'user@example.com' 
///     returning &esValido, &mensaje

Procedure ValidarEmail
  Parm in:pEmail
  Parm out:oEsValido Boolean
  Parm out:oMensaje
  
  Code
    // Implementación
```

### Comentarios útiles

```geneexus
// ✓ Comentarios que explican el POR QUÉ
Trigger BeforeUpdate
  Code
    // Validar estado transicional: Solo se puede ir de 
    // Pendiente → Confirmado, no el inverso
    If &EstadoAnterior = 'Confirmado' and &EstadoNuevo = 'Pendiente'
      msg = 'No se puede revertir a Pendiente'
      stop
    EndIf
```

## 8. Testing

### Crear Procedures testables

```geneexus
// ✓ BIEN: Lógica aislada, fácil de testear
Procedure CalcularPrecioFinal
  Parm in:pPrecioBase (Numeric)
  Parm in:pDescuento (Numeric)
  Parm in:pImpuesto (Numeric)
  Parm out:oPrecioFinal (Numeric)
  
  Code
    &oPrecioFinal = (&pPrecioBase - &pDescuento) * (1 + &pImpuesto)

// Casos de test:
// Test 1: 100 - 10 * 1.21 = 108.9
// Test 2: 0 - 0 * 1.21 = 0
// Test 3: 100 - 100 * 1.21 = 0
```

## 9. Reutilización

### Crear WebComponents reutilizables

```geneexus
// ✓ Componente simple y reutilizable
WebComponent DateRangeFilter
  Parm in:pFechaInicialPorDefecto (Date)
  Parm out:oFechaInicio (Date)
  Parm out:oFechaFin (Date)
  
  // Usado en múltiples WebPanels:
  // - ReportVentas
  // - ReportGastos
  // - ReportInventario
```

### Procedures de validación genéricos

```geneexus
// Reutilizable en múltiples Transactions
Procedure ValidarEmailUnico
  Parm in:pEmail
  Parm in:pExcluirId (Numeric) optional
  Parm out:oEsUnico Boolean
  
  Code
    If &pExcluirId is not null
      &oEsUnico = not There is Usuario 
        where Email = &pEmail and Id <> &pExcluirId
    Else
      &oEsUnico = not There is Usuario where Email = &pEmail
    EndIf
```

## 10. Antipatrones a evitar

### ❌ Antipatrón 1: Lógica compleja en WebPanel

```geneexus
// MAL
WebPanel Dashboard
  Events
    Start
      For each Venta
        For each Producto
          For each Cliente
            // 200 líneas de lógica compleja
          EndFor
        EndFor
      EndFor
```

**Solución:** Mover a Procedure

### ❌ Antipatrón 2: Parámetros sin validar

```geneexus
// MAL
Procedure ProcesarVenta
  Parm in:pMontoTotal
  Parm in:pProductoId
  
  Code
    // Procesar directamente sin validar
    Update Producto Set Stock = Stock - 1 Where Id = &pProductoId
```

**Solución:** Validar siempre

### ❌ Antipatrón 3: Triggers con lógica compleja

```geneexus
// MAL
Trigger AfterInsert
  Code
    For each relatedRecord
      Update otherTable
      Update anotherTable
      Call ExternalAPI
    EndFor
```

**Solución:** Trigger simple + Procedure para lógica pesada

### ❌ Antipatrón 4: WebPanels sin reutilización

```geneexus
// MAL: DatePicker duplicado en 10 WebPanels
WebPanel ReporteVentas
  Web Form
    Edit fechaInicio 'Desde' type=Date

WebPanel ReporteGastos
  Web Form
    Edit fechaInicio 'Desde' type=Date  // Duplicado

// BIEN: Usar WebComponent
WebPanel ReporteVentas
  Web Form
    WebComponent DateRangeFilter
```

## Checklist para código de calidad

- [ ] Nombres claros y descriptivos
- [ ] Funciones con responsabilidad única
- [ ] Validación de entrada en todos los Procedures
- [ ] Manejo de errores con Try-Catch
- [ ] Rules en Transactions para validaciones
- [ ] Triggers simples (< 20 líneas)
- [ ] Índices en campos buscados
- [ ] Documentación en Procedures
- [ ] WebComponents para UI reutilizable
- [ ] Testing de Procedures críticos
- [ ] Sin lógica en WebPanels (solo presentación)
- [ ] Código DRY (Don't Repeat Yourself)

## Referencias

- GeneXus Documentation: https://docs.genexus.com
- GeneXus Wiki: https://wiki.genexus.com
- Best Practices Community: https://community.genexus.com

## Patrones de Arquitectura

### Repository Pattern

```geneexus
// Repositorio encapsulado como Procedure
Procedure ClienteRepositorio_ObtenerPorId
  Parm in:pClienteId (Numeric)
  Parm out:oCliente (ClienteDto)

  Code
    For each Cliente where ClienteId = &pClienteId
      &oCliente.Id = ClienteId
      &oCliente.Nombre = ClienteNombre
      &oCliente.Email = Email
    EndFor

Procedure ClienteRepositorio_ObtenerTodos
  Parm out:oClientes (Collection of ClienteDto)

  Code
    &oClientes = new()
    For each Cliente
      &dto = new()
      &dto.Id = ClienteId
      &dto.Nombre = ClienteNombre
      &dto.Email = Email
      &oClientes.Add(&dto)
    EndFor

Procedure ClienteRepositorio_Guardar
  Parm in:pCliente (ClienteDto)
  Parm out:oSuccess Boolean

  Code
    New Cliente
      ClienteId = &pCliente.Id
      ClienteNombre = &pCliente.Nombre
      Email = &pCliente.Email
    EndNew
    &oSuccess = success

Procedure ClienteRepositorio_Eliminar
  Parm in:pClienteId (Numeric)
  Parm out:oSuccess Boolean

  Code
    Delete Cliente where ClienteId = &pClienteId
    &oSuccess = success
```

### Service Locator

```geneexus
// Fábrica de servicios (Service Locator)
Procedure ServicioFactory_ObtenerServicio
  Parm in:pNombreServicio
  Parm out:oResultado

  Code
    If &pNombreServicio = 'Cliente'
      Call 'ClienteService.Procesar' returning &oResultado
    Else
      If &pNombreServicio = 'Pago'
        Call 'PagoService.Procesar' returning &oResultado
      Else
        If &pNombreServicio = 'Notificacion'
          Call 'NotificacionService.Enviar' returning &oResultado
        EndIf
      EndIf
    EndIf
```

### Dependency Injection

```geneexus
// Inyección de dependencias por parámetro
Procedure ClienteService
  Parm in:pClienteId (Numeric)
  Parm in:pRepositorio
  Parm in:pLogger
  Parm out:oResultado (ClienteDto)

  Code
    &pLogger.Log('Procesando cliente: ' + &pClienteId.ToString())
    &cliente = &pRepositorio.ObtenerPorId(&pClienteId)
    If &cliente.Success()
      &pLogger.Log('Cliente cargado exitosamente')
      &oResultado = &cliente
    Else
      &pLogger.Error('Cliente no encontrado')
    EndIf
```

## Logging y Auditoría

### Logging en Procedures

```geneexus
Procedure ProcesarClienteConLogging
  Parm in:pClienteId (Numeric)
  Parm out:oSuccess Boolean

  Code
    msg('Iniciando procesamiento de ' + &pClienteId.ToString())
    &oSuccess = false

    &clienteBC = new()
    &clienteBC.Load(&pClienteId)
    If not &clienteBC.Success()
      msg('Fallo al cargar cliente: ' + &pClienteId.ToString())
      Return
    EndIf

    msg('Cliente cargado: ' + &clienteBC.Name)

    &clienteBC.TotalMonto = &clienteBC.TotalMonto * 1.1
    &clienteBC.Save()

    If &clienteBC.Success()
      msg('Cliente actualizado exitosamente')
      &oSuccess = true
    Else
      msg('Fallo al guardar cliente')
    EndIf
```

### Auditoría de Acceso a Datos

```geneexus
Procedure ClienteDataProviderAuditado
  Parm in:pClienteId (Numeric)
  Parm out:oCliente (ClienteDto)
  Parm out:oSuccess Boolean

  Code
    &oSuccess = false

    // Registrar acceso en log de auditoría
    New AuditLog
      AuditLog.Accion = 'READ'
      AuditLog.Tabla = 'Cliente'
      AuditLog.RegistroId = &pClienteId
      AuditLog.FechaHora = Now()
      AuditLog.UsuarioId = &GxUser.Id
    EndNew

    // Obtener datos
    For each Cliente where ClienteId = &pClienteId
      &oCliente.Id = ClienteId
      &oCliente.Nombre = ClienteNombre
      &oCliente.Email = Email
      &oSuccess = true
    EndFor
```



---

# Logging en GeneXus 18

## ¿Qué es el Logging?

GeneXus provee el objeto externo Log para registrar eventos de auditoría y depuración del lado del servidor y del cliente.

## Definición de Variable

```genexus
Variables
    &Log (Log)
```

## Métodos de Logging

```genexus
&Log.Debug("Mensaje de depuración", "Modulo.Componente")
&Log.Info("Operación exitosa", "Ventas.Factura")
&Log.Warning("Timeout en conexión", "Integration.Gateway")
&Log.Error("Error al actualizar stock", "Inventory.Stock")
&Log.Fatal("Conexión de BD perdida", "System.Infrastructure")
```

## Niveles de severidad

| Nivel | Valor | Uso |
|-------|-------|-----|
| Debug | 1 | Detalles de depuración |
| Info | 2 | Información operativa |
| Warning | 3 | Condiciones de advertencia |
| Error | 4 | Condiciones de error |
| Fatal | 5 | Fallos críticos |

## Buenas prácticas
- No loguear datos sensibles (passwords, tokens, API keys)
- Tópicos con formato `Modulo.Componente`
- Preferir métodos especializados sobre `&Log.Write()`

## Referencias
- Skill TDD: `skills-templates/skills/logging_standard.md`

