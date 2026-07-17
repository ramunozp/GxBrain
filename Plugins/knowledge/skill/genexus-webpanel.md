<!-- skill -->
# WebPanel — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un WebPanel..."
- "agrega un formulario web para..."
- "implementa la pantalla de búsqueda/listado/detalle..."
- "agrega un evento a..."
- "modifica los eventos/variables/reglas del WebPanel..."
- "agrega un botón con evento en..."
- "implementa el Start/Refresh/Load de..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-webpanel-rag.md`

## Secuencia de herramientas

### Caso: Crear WebPanel nuevo

1. `check_object_exists` (objectName, objectType: "WebPanel") → verificar que no exista
2. `create_object` (name, type: "WebPanel", [folder])
3. `get_variables_part` → verificar variables existentes
4. Para variables primitivas: `add_variable` (variableName, type, length)
5. Para variables SDT: `add_sdt_variable` (variableName, sdtName, sdtModule, isCollection)
6. Construir eventos Start, Refresh, Load con `add_event` para cada uno
7. Si hay reglas parm: `add_rule` (content: "parm(in: &pVar);")
8. Para el layout/grilla del formulario: `set_webform_content` (objectName, content: GxMultiForm XML) —
   NUNCA `set_part_content` con partName "WebFormPart", esa combinación no existe y GeneXus la rechaza

### Caso: Agregar evento a WebPanel existente

1. `check_object_exists` → confirmar existencia
2. `get_events_part` → leer eventos actuales (para no duplicar)
3. `add_event` (objectName, eventName, eventCode) → agrega SIN borrar existentes
4. Si el evento requiere variables: verificar con `get_variables_part` y agregar si faltan

### Caso: Modificar eventos existentes de WebPanel

1. `check_object_exists` → confirmar existencia
2. `get_events_part` → leer todos los eventos actuales
3. Construir el contenido completo actualizado (incluye TODOS los eventos)
4. `set_part_content` (partName: "EventsPart", content: contenido completo)

### Caso: Modificar variables de WebPanel

1. `check_object_exists` → confirmar existencia
2. `get_variables_part` → verificar variables existentes
3. Para variable nueva primitiva: `add_variable`
4. Para variable nueva SDT: `add_sdt_variable`

### Caso: Modificar reglas de WebPanel

1. `check_object_exists` → confirmar existencia
2. `get_rules_part` → leer reglas actuales
3. `add_rule` si se agrega una regla nueva (no borra existentes)
4. O `set_part_content` (partName: "RulesPart") si se reemplaza todo

## Validación obligatoria
Aplicar `knowledge/standards/webpanel_standard.md`:
- **Fase Red** antes de escribir código (reglas R1-R7)
- **Fase Green** si GeneXus rechaza el Save() (correcciones C1-C3)

## Restricciones críticas (del standard)

| Regla | Descripción |
|-------|-------------|
| R1 | Form debe tener controles HTML o Abstract definidos |
| R2 | Variables usadas en pantalla DEBEN estar declaradas |
| R3 | Debe existir al menos el evento `Start` para inicialización |
| R7 | Botones DEBEN tener evento asignado — sin handler, click no hace nada |
| SDK | **SourcePart NO disponible** en WebPanel — NUNCA usar `get_source_part` / `set_part_content` con part=Source para WebPanel |
| SDK | **WebFormPart NO se edita con `set_part_content`** — esa tool solo soporta SourcePart/RulesPart/EventsPart/ServiceGroupSourcePart. Para el layout/grilla usar la tool dedicada `set_webform_content` |

### Parts válidos para WebPanel
- `get_events_part` / `set_part_content` (EventsPart) — SI disponible
- `get_rules_part` / `add_rule` — SI disponible
- `get_variables_part` / `add_variable` / `add_sdt_variable` — SI disponible
- `get_source_part` — NO disponible en WebPanel (SDK limitation)
- Layout/grilla (WebFormPart) — usar `set_webform_content` (objectName, content: GxMultiForm XML), NUNCA `set_part_content`

### Orden de ejecución de eventos
1. `Start`
2. `Refresh` → `<grid>.Refresh`
3. `Load` → `<grid>.Load` (una ejecución por fila)
4. Eventos de usuario: `Enter`, botones, control events
