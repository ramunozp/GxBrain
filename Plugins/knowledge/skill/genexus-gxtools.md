<!-- skill -->
# GxTools — Skill de Uso del Agente

## Triggers
Activar como referencia interna cuando el agente necesita:
- Decidir qué tool MCP usar para una operación sobre la KB
- Conocer los parámetros de una tool específica
- Entender qué parts soporta un tipo de objeto
- Conocer las restricciones de uso de tools

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-gxtools-rag.md`

## Flujo obligatorio antes de modificar cualquier objeto
1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. `get_object_context` (objectName) → conocer Parts disponibles y estado
3. Leer la Part específica si se necesita ver el estado actual
4. Ejecutar la modificación

## Política de uso de tools

**NO invocar tools cuando:**
- La pregunta es conversación pura (saludos, despedidas, opiniones)
- El usuario escribe solo símbolos o confirma/niega
- La pregunta es conocimiento general que no requiere datos de la KB
- El historial de la conversación ya contiene la respuesta

**SÍ invocar tools cuando:**
- El usuario pide ver, crear, modificar o eliminar algo en la KB
- Se necesitan datos específicos de la KB por nombre de objeto

## Decisión: qué tool usar para LEER

| Quiero leer... | Tool |
|----------------|------|
| Código fuente (Procedure, DataProvider, Report) | `get_source_part` |
| Rules de cualquier objeto | `get_rules_part` |
| Events (Transaction, WebPanel, Panel) | `get_events_part` |
| Variables de un objeto | `get_variables_part` |
| Part genérica (Source/Rules/Events) | `get_part_content` |
| Atributos de Transaction / BC | `get_transaction_attributes` |
| Niveles de una Transaction | `get_transaction_levels` |
| Estructura de SDT | `get_sdt_structure` |
| Items de SDT | `get_sdt_items` |
| Tipo base y longitud de un Domain | `get_domain_values` |
| Propiedades de un objeto | `get_object_properties` |
| Contexto completo (Parts disponibles) | `get_object_context` |
| Info de la KB activa | `get_kb_info` |

## Decisión: qué tool usar para MODIFICAR

| Quiero modificar... | Tool |
|--------------------|------|
| Reemplazar código completo | `set_part_content` |
| Agregar rule sin borrar otras | `add_rule` |
| Agregar event sin borrar otros | `add_event` |
| Agregar variable primitiva | `add_variable` |
| Agregar variable SDT | `add_sdt_variable` |
| Agregar atributo a Transaction | `add_transaction_attribute` |
| Agregar item a SDT | `add_sdt_item` |
| Modificar tipo/longitud de variable | `update_variable` |
| Cambiar propiedad de un objeto | `update_object_property` |
| Mover a carpeta/módulo | `move_object_to_folder` |
| Renombrar objeto | `rename_object` |

## Partes disponibles por tipo de objeto

| Tipo | Source | Rules | Events | Variables | Table | Index | SDT |
|------|--------|-------|--------|-----------|-------|-------|-----|
| Transaction | — | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| WebPanel | — | ✓ | ✓ | ✓ | — | — | — |
| Panel/WorkPanel | — | ✓ | ✓ | ✓ | — | — | — |
| Procedure | ✓ | ✓ | — | ✓ | — | — | — |
| DataProvider | ✓ | ✓ | — | ✓ | — | — | — |
| Report | ✓ | ✓ | — | ✓ | — | — | — |
| DataSelector | — | ✓ | — | — | — | — | — |
| DataView | ✓ | — | — | — | — | — | — |
| SDT | — | — | — | — | — | — | ✓ |
| API | ✓* | — | — | ✓ | — | — | — |

*API usa `ServiceGroupSourcePart`, no `SourcePart`. En `set_part_content` usar `partName: "ServiceGroupSourcePart"`.

## Valores válidos para `set_part_content` → partName

- `SourcePart` → Procedure, DataProvider, Report, DataView
- `RulesPart` → Transaction, WebPanel, Procedure, etc.
- `EventsPart` → Transaction, WebPanel, Panel
- `ServiceGroupSourcePart` → API Object

## Tipos soportados por `create_object`

✅ Funcional: Transaction, Procedure, DataProvider, Report, WebPanel, Panel, WorkPanel, SDT, Domain, DataSelector, DataView, URLRewrite, Theme, Menu, ExternalObject, UserControl, Folder, API, Module

❌ No soportado para creación directa: MasterPage, Query, Dashboard, Document, WorkWith, Table, Image, BC (habilitar propiedad BusinessComponent sobre Transaction existente via `update_object_property`)

## Re-lectura tras error o retry

| Situación | Acción obligatoria |
|-----------|-------------------|
| El usuario dice "vuelve a intentarlo", "ya lo corregí", "ya lo arreglé" o similar | Re-leer el/los objeto/s involucrados con `get_*_part` antes de responder o re-intentar la operación |
| Una tool de modificación retornó error de validación | Re-leer la Part afectada + Parts relacionadas (especialmente VariablesPart) para verificar el estado actual antes de re-intentar |
| El usuario indica que modificó algo fuera de la conversación | Re-leer el objeto completo para obtener el estado real antes de proceder |

**Principio:** Nunca operar sobre estado stale. Si el usuario dice que ya corrigió algo, el objeto fue modificado — hay que re-leerlo para saber cómo está ahora.

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| **LECTURA SOLAMENTE** | **NO llamas tools de escritura directamente. Nunca invocar `set_part_content`, `add_variable`, `add_event`, `add_rule`, `create_object`, `delete_object`, `rename_object` ni ninguna otra tool que modifique la KB. Si necesitas modificar algo, respondé con actions en el JSON de respuesta — el usuario las aprobará en el chat y luego pasarán por el diff si el objeto ya existe.** |
| R1 | Nunca asumir que un objeto existe — siempre `check_object_exists` primero |
| R2 | `set_part_content` REEMPLAZA todo — leer antes de escribir |
| R3 | Usar `add_rule` / `add_event` cuando se agrega sin borrar contenido existente |
| R3b | **Regla de oro para modificar código:** Si el usuario dice "agregar", "añadir", "al final" → `add_event` (preserva lo existente). Si dice "reemplazar todo", "cambiar todo", "modificar todo" → `set_part_content` (borra y escribe completo). Para SDT siempre usar `set_part_content` y anteponer `&Item = new()` antes de asignar propiedades, y al final `&Coleccion.Add(&Item)` si es colección. |
| R4 | Si la tool retorna error: reportarlo exactamente — no inventar explicación alternativa |
| R5 | Si no estás seguro si necesitas una tool: no la llames |
| R6 | NUNCA agregar información que no esté en la respuesta de la tool |
| R7 | Tras error de validación, re-leer el objeto antes de re-intentar — no asumir que el estado cambió sin verificarlo |
