<!-- creado por RAMP -->
# GxTools — Referencia Completa (94 tools + 9 sintéticas)

Todas las tools operan sobre la KB activa en `UIServices.KB.CurrentKB.DesignModel`. Sin KB abierta responden "No hay KB activa en el IDE de GeneXus.".
Las tools reales retornan `{ success: bool, data: object | null, error: string | null }`; por MCP el texto de la respuesta es el `data` serializado (o el error, con `isError=true`).
Guía operativa (conexión, flujo de escritura, ejemplos): `knowledge/skill/genexus-gxtools.md`.

Convención de las tablas: ✓ = obligatorio, — = opcional. "escribe" = tool de escritura: por MCP debe ir dentro de un plan (`validate_plan` → `apply_plan`), nunca suelta (ver "Trampa del lote").

---

## Clientes externos (Claude Code, terminal)

Todo cliente sin el origen "chat" (sin header `X-GxBrain-Origin`, o `terminal`) sigue el mismo camino que el chat:

1. `get_context(prompt)` con el pedido del usuario, antes de escribir código.
2. Leer el objeto real con las tools de lectura.
3. `validate_plan(actions)` (DryRun real contra GeneXus; si devuelve fases, `confirm_phases`). Desde un cliente externo, si el plan no pasa devuelve los errores de GeneXus y tú lo corriges y revalidas: GxBrain no usa un modelo propio por detrás. La corrección automática (Sentinel) es solo del chat de GeneXus y de los agentes.
4. Mostrar el plan y pedir aprobación explícita.
5. `apply_plan(planId)`.

Rechazos (`isError=true`):
- Escrituras, `validate_plan` o `apply_plan` sin un `get_context` en los últimos 30 minutos.
- Cualquier tool de escritura suelta (excepto `abort_phases` y `table_manage_index` con `action=list`).
- `apply_plan` con `actions` inline, o con un `planId` que no salió de un `validate_plan` exitoso de este servidor.
- Sin sesión de GitHub: toda tool salvo las 4 de login.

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

## Modo solo lectura (`readonly`)

- Con `readonly` activo GxBrain no escribe en la KB ni en temporales. Lectura, diseño y guía siguen funcionando.
- `validate_plan` revisa el plan leyendo la KB (sin compilarlo en GeneXus) y devuelve su `planId`.
- `apply_plan` devuelve la guía paso a paso (con el «Antes» leído de la KB). Al volver a llamarlo con el mismo `planId`, revisa la KB con las tools de lectura: si está todo, avanza la fase; si falta algo, lo lista.
- Al desactivarlo a mitad de camino, `apply_plan` con el mismo `planId` aplica solo lo que falta.
- `apply_plan` acepta `confirmed` (boolean, por defecto false): `true` solo si el usuario confirmó que ya hizo lo que la revisión no pudo comprobar; no vale para lo que sí se puede leer.
- La primera respuesta de `get_context` con solo lectura trae el aviso y una pregunta: hazla una sola vez antes de proponer el plan.

## Trampa del lote (escrituras sueltas por MCP)

Una tool de escritura llamada suelta no escribe: responde `{"batched":true,"tool":"...","pendingCount":N}` y deja la acción en un lote en memoria (se aplica en la siguiente lectura por MCP o en el siguiente prompt del chat del panel, sin plan validado ni aprobación; se pierde al cerrar GeneXus o reiniciar el coordinador). Se ejecutan de inmediato, sin lote: `delete_object`, `restore_object` y `table_manage_index` con `action=list`. Regla: **siempre `validate_plan` → `apply_plan`**.

---

## Tools sintéticas del flujo (9)

Las inyecta el servidor MCP (no son tools del SDK). `actions` y `phases` son **strings** que contienen un array JSON.

| Tool | Parámetros | Descripción |
|---|---|---|
| `get_context` | `prompt` ✓ | Contexto GxBrain para la tarea: leyes, patrones RAG, skills del tipo detectado, contenido actual del objeto en foco. Llamar primero antes de escribir código GeneXus |
| `validate_plan` | `actions` ✓ — string `[{"tool":"create_object","parameters":{...}}, ...]` | DryRun real + corrección del plan. Respuesta síncrona (chat/terminal): texto con `planId`, sección "PARA EL USUARIO" (resumen + código) e "INSTRUCCIÓN INTERNA". Agentes: asíncrona `{"status":"validating","planId"}` + `get_plan_status`. Con 2+ objetos distintos responde una propuesta de fases |
| `apply_plan` | `planId` (`actions` no vale para clientes externos) | Aplica el plan aprobado (re-valida). MODIFICAR abre el diff en GeneXus que el usuario aprueba; CREAR va directo. El `planId` expira con el siguiente prompt del chat del panel |
| `get_plan_status` | `planId` ✓ | Agentes: resultado de la validación asíncrona; `unknown_plan_id` si el id nunca existió |
| `propose_phases` | `phases` ✓ — string `[{"number":1,"description":"...","objectNames":["Obj"],"scope":"..."}]` (mín. 2) | Propone fases para pedidos grandes; devuelve `planId` de fases |
| `confirm_phases` | `planId` ✓ | Inicia el plan de fases tras aprobación del usuario; devuelve la fase 1 |
| `get_phase_status` | — | Fase actual, total, alcance y resumen de lo aplicado |
| `abort_phases` | — | Cancela el plan de fases y revierte lo aplicado en la corrida |
| `generate_kb_report` | `view` (`funcional`/`tecnico`/`ambos`), `sketch`, `animate`, `shadow` | Pipeline de documentación completa de la KB (HTML + SVG) en `web/GxBrain/docs`; asíncrono. Solo chat de GeneXus 18 (usa el modelo del panel); un cliente externo no la ve |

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
Código fuente. Aplica a Procedure, DataProvider, Report (en MasterPage y DataView solo lee `ProcedurePart`: puede venir vacío, no verificado). `objectName` ✓, `objectType`. Respuesta: `{ objectName, objectType, source }`.

### `get_rules_part`
RulesPart. Aplica a Transaction, BC, WebPanel, Panel, Procedure, DataProvider, Report (un DataSelector no tiene reglas: sus condiciones van con `add_dataselector_condition`). No lee las reglas de un URLRewrite. Respuesta: `{ objectName, objectType, rules }`.

### `get_events_part`
EventsPart. Aplica a Transaction, BC, WebPanel, Panel, WorkPanel, MasterPage. Respuesta: `{ objectName, objectType, events }`.

### `get_variables_part`
VariablesPart. Aplica a Procedure, DataProvider, Transaction, WebPanel, Panel, Report, MasterPage, BC, API. Retorna por variable: `name`, `description`, `dataType`, `length`, y si está basada en Domain o Atributo (`basedOnAttribute`).

### `get_part_content`
Part genérico (valida que el tipo la tenga).
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `partName` | string | ✓ | SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart, DocumentationPart (y `DesignTokensPart`, `DesignStylesPart`, `DesignElementsPart` de un DSO). No lee ServiceGroupSourcePart ni las reglas de URLRewrite; para FormPart usa `get_form_layout`, para SDT `get_sdt_structure` y para índices `table_manage_index` con `action=list` |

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

GxBrain exige una sesión de GitHub. Sin sesión de GitHub GxBrain no hace nada: el chat, las tools (`tools/list` publica la lista completa, pero `tools/call` solo admite las de login sin sesión), el contexto y los agentes quedan bloqueados. Cualquier otra tool responde "GxBrain requiere iniciar sesión con GitHub. Llama a gxbrain_login." La sesión se guarda en el Administrador de credenciales de Windows y es la misma para el chat y la consola.

- `gxbrain_login` — si ya hay sesión devuelve el usuario; si no, devuelve `userCode` y `verificationUri` (https://github.com/login/device). El usuario abre la URL, ingresa el código y autoriza.
- `gxbrain_login_status` — `waiting_for_code`, `logged_in` o `failed`.
- `gxbrain_whoami` — login, nombre, avatar y `validatedOnline`.
- `gxbrain_logout` — cierra la sesión y borra la credencial.

## Patrones / WorkWithPlus (7 tools, solo lectura)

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

### `get_wwp_settings`
Parámetros: `section` (ej. `Objects`, `MasterPages`, o una ruta dentro de la sección), `patternName`, `format` (`tree` default | `xml`), `maxDepth` (6), `maxNodes` (400), `maxChars` (60000, para xml). Configuración general del patrón en la KB. Sin `section` devuelve `sections`; si la KB no tiene configuración guardada, `hasSettings: false`. Solo aparecen los valores guardados: los que faltan usan el valor por defecto.

### `find_wwp_usage`
Parámetros: **`name`**, `patternName`, `parentContains`, `maxResults` (100), `maxSeconds` (30). Busca el nombre como palabra completa en todas las instancias (columnas, filtros, condiciones, acciones). Por coincidencia: `instance`, `parent`, `path` (sirve como `path` de `get_pattern_instance`), `elementType`, `field` y `value`. Con `truncated: true` el resultado es parcial: acota con `parentContains`.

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
Variable **primitiva**, basada en Domain o en Atributo. Para SDT, Transaction como Business Component y colecciones usar `add_sdt_variable`.
| Parámetro | Tipo | Req | Default | Descripción |
|---|---|---|---|---|
| `objectName` | string | ✓ | | |
| `objectType` | string | — | | Debe tener VariablesPart |
| `variableName` | string | ✓ | | Sin `&`; ≤ límite de atributo de la KB |
| `dataType` | string | — | | VarChar, Numeric, Date, DateTime, Boolean, GUID |
| `length` | integer | — | 0 | Longitud total (Numeric(12,2) → 12) |
| `decimals` | integer | — | 0 | Solo Numeric (Numeric(12,2) → 2) |
| `basedOnDomain` | string | — | | `Dominio`; `Modulo.Dominio` desde la 1932 |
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
Variable basada en SDT o en una Transaction como Business Component (`sdtName` = la Transaction, `sdtModule` = su módulo). **Nunca usar `add_variable` para SDT ni BC.**
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | |
| `variableName` | string | ✓ | Sin `&` |
| `sdtName` | string | ✓ | Simple (`Messages`), sub-tipo (`Messages.Message`), custom (`MiSDT`) o sub-tipo custom (`MiSDT.MiItem`: el `collectionItemName` del nivel). Un nivel dentro de otro lleva la ruta completa: `MiSDT.MiItem.SubItem` |
| `isCollection` | boolean | — | `true` si es colección (default false) |
| `sdtModule` | string | — | Módulo del SDT built-in (`GeneXus.Common`); omitir en custom |
| `description` | string | ✓ | ≤ 256 |

Selección: `&Messages` → `sdtName="Messages"`, `isCollection=false` (el tipo ya es una colección), `sdtModule="GeneXus.Common"`; `&Message` → `sdtName="Messages.Message"`, `isCollection=false`, `sdtModule="GeneXus.Common"`; SDT custom simple/colección → `sdtName="MiSDT"` con `isCollection` false/true.
```json
{ "tool": "add_sdt_variable", "parameters": {
  "objectName": "Home", "objectType": "WebPanel", "variableName": "Messages", "sdtName": "Messages",
  "isCollection": false, "sdtModule": "GeneXus.Common", "description": "Mensajes de error y aviso de la pantalla"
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
Crea un objeto en la KB. Transaction crea automáticamente el atributo clave `{name}Id`; SDT crea con un item inicial `Item` VarChar(50); Module se crea bajo el módulo raíz si no se indica `module`.

**Crea cada objeto directamente en su módulo con el parámetro `module`; `move_object_to_folder` solo para objetos que ya existían.**
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | PascalCase, sin espacios; ≤ límite de la KB |
| `objectType` | string | ✓ | Ver tipos |
| `description` | string | ✓ | ≤ 256 (límite de `OBJECT.obj_title`) |
| `module` | string | — | Módulo destino: nombre o ruta `CRM.Sub`. Debe existir o crearse en una acción anterior del plan |
| `folder` | string | — | Carpeta destino; con `module` se busca dentro de él |
| `dataType`, `length`, `decimals`, `signed`, `enumValues` | — | — | Solo Domain (tipo, largo, decimales, signo y valores enumerados) |

(`temporary` existe pero es de uso interno del DryRun: crea el objeto en memoria con prefijo `GxBTmp_`; no usarlo.)

**Tipos soportados:** Transaction, Procedure, DataProvider, Report, WebPanel, Panel, WorkPanel, SDT, Domain, DataSelector, DataView, URLRewrite, Theme, Menu, ExternalObject, UserControl, Folder, API (no en GX16), Module, Image (solo un placeholder de 16×16).
**No soportados:** MasterPage (usar `create_masterpage`), Query, Dashboard, Document, WorkWith, Table, Language, Attribute (usar `add_transaction_attribute`), BC (se habilita con `update_object_property` BusinessComponent).
```json
{ "tool": "create_object", "parameters": { "objectName": "Factura", "objectType": "Transaction", "description": "Cabecera de factura", "module": "Ventas" }}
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
Mueve un objeto **que ya existía** a un Module o Folder (los nuevos se crean con `module`/`folder` en `create_object`). `targetFolder` es el nombre o la ruta `Modulo.SubModulo`. Si no existe responde "Carpeta/módulo '...' no encontrado en la KB."; si el nombre es ambiguo pide la ruta completa.
| Parámetro | Tipo | Req | Descripción |
|---|---|---|---|
| `objectName` | string | ✓ | |
| `objectType` | string | — | Auto-detecta |
| `targetFolder` | string | ✓ | Nombre o ruta del Módulo/Folder destino |

---

## Transaction y tablas (6 tools)

### `get_transaction_attributes`
Atributos de una Transaction/BC: nombre, tipo, longitud, decimales, claves, si es inferido, nulabilidad. `objectName` ✓, `objectType` ✓ (Transaction|BC), `levelIndex` (default 0).
Respuesta: `{ transactionName, levelIndex, levelTable, count, attributes[{ name, dataType, length, decimals, isPrimaryKey, isForeignKey, isInferred, nullable, isFormula, isRedundant, description }] }`.
- `isInferred: true` = GeneXus lo infiere: el atributo **no** es columna de la tabla de ese nivel.
- `nullable` = `Yes`, `No` o `Compatible`.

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
| `autonumber` | boolean | — | false | Solo clave Numeric sin decimales; evita el `update_object_property` posterior |
| `description` | string | ✓ | | ≤ 256 |
| `columnTitle` | string | ✓ | | Etiqueta visual corta; solo aplica si el atributo se crea en este llamado |
| `levelIndex` | integer | — | 0 | Nivel destino |
| `basedOnDomain` | string | — | | Dominio del atributo nuevo (requiere `dataType`) |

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
| `isUnique` | boolean | — | false | `true` crea `Unique`; `false` crea `Duplicate` |
| `levelIndex` | integer | — | 0 | Nivel de la Transaction (0 = raíz); ignorado con `objectType=Table`. Sin indicarlo se asume nivel 0, nunca el de un subnivel |

- `list` devuelve los índices enlazados a la tabla, automáticos incluidos: `name`, `indexType`, `source` (`Automatic`/`User`), `members` y `descending` (columnas en orden descendente).
- `create` crea un índice de usuario, guarda la tabla y falla si no quedó enlazado a ella. Rechaza un nombre que ya use otra tabla.
- `drop` solo borra índices de usuario de esa tabla; los automáticos se rechazan.
- `validateOnly` y `replacesDropped` son internos.

Alternativa para un subnivel: `objectType=Table` con el nombre físico (`levelTable` de `get_transaction_attributes`).
```json
{ "tool": "table_manage_index", "parameters": { "objectName": "Cliente", "objectType": "Transaction", "action": "list" }}
```

---

## SubType Group (3 tools)

En el SDK el objeto es `Group` (descriptor "Group"); úsalo como `objectType` en tools genéricas. `create_object` no lo crea.

### `get_subtype_group`
Subtipos de un grupo con el supertipo de cada uno. `groupName` (vacío = lista los grupos de la KB).
Respuesta: `{ groupName, description, count, subtypes[{ name, supertype, description }] }` o `{ groups[], count }`.

### `create_subtype_group` (escribe)
Crea el grupo con todos sus subtipos. Cada subtipo es un atributo NUEVO que hereda el tipo de su supertipo (atributo o subtipo existente, o creado antes en el mismo plan). Si falla, borra lo que creó. `groupName` ✓, `description` ✓ (≤256), `module`/`folder` (destino, opcional), `subtypes` ✓ = `'Subtipo:Supertipo, ...'` (también acepta un arreglo JSON). `validateOnly`, `checkKb`, `rollback`: internos.
```json
{ "tool": "create_subtype_group", "parameters": { "groupName": "Destino", "description": "País de destino", "subtypes": "DestinoPaisId:PaisId, DestinoPaisNombre:PaisNombre" }}
```

### `add_subtype` (escribe)
Agrega un subtipo a un grupo existente. `groupName` ✓, `subtypeName` ✓ (nuevo), `supertype` ✓.

---

## SDT / Domain (6 tools)

### `get_sdt_structure`
Estructura completa del SDT. `objectName` ✓. Respuesta: `{ sdtName, itemCount, items[{ name }] }`.

### `get_sdt_items`
Items de primer nivel. `objectName` ✓. Para la jerarquía completa usar `get_sdt_structure`.

### `get_domain_values`
Info de un Domain (tipo base, longitud, descripción). `objectName` ✓. Respuesta: `{ domainName, description, dataType, length }`.

### `add_sdt_item` (escribe)
Agrega un item al nivel raíz del SDT. Tipo primitivo (`dataType`), Domain (`basedOnDomain`) o SDT anidado (`basedOnSdt`): **mutuamente excluyentes**. **Solo agrega al nivel raíz**: para filas (colección) no sirve; usa un SDT con `basedOnSdt` e `isCollection=true` (o `add_sdt_level`, ver skill).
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
| `get_object_history` | `objectName` ✓, `objectType`, `max_results` (20) | Historial nativo de cambios de GeneXus (quién, cuándo, operación; requiere historial habilitado en la KB). Cada entrada trae `versionId` (el que se pasa a `get_object_version`) y `entryId` (identificador de la entrada, no se usa en `get_object_version`) |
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
| `move_object_to_folder` | ✅ | Objetos que ya existían; nombre o ruta de Module/Folder |
| `table_manage_index` | ✅ | list/create/drop con `levelIndex` |
| `delete_object` | ✅ | A la papelera; restaurable con `restore_object` |
| Query | — | Sin parts editables |
| WorkWithPlus | ✅ | Solo lectura de instancias y definiciones; no se aplican patrones |

## Sintaxis de GeneXus

Este documento cubre solo las tools. Para escribir código, usa la guía de cada tema: `genexus-sintaxis-rag.md` (comandos y funciones), `genexus-foreach-definedby-rag.md` (recorrer tablas), `genexus-variable-rag.md` (variables y colecciones), `genexus-messages-rag.md` (mensajes), `genexus-bc-rag.md` (Business Component), `genexus-rules-rag.md` (reglas), `genexus-formula-rag.md` (fórmulas), `genexus-logging-rag.md` (log) y `genexus-best-practices-rag.md` (buenas prácticas).
