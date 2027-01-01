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
2. `create_object` (objectName, objectType: "WebPanel", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `get_variables_part` → verificar variables existentes
4. Para variables primitivas: `add_variable` (objectName, variableName, dataType, length, description, columnTitle)
5. Para variables SDT: `add_sdt_variable` (objectName, variableName, sdtName, sdtModule, isCollection, description)
6. Construir eventos Start, Refresh, Load con `add_event` para cada uno
7. Si hay reglas parm: `add_rule` (objectName, rule: "parm(in: &pVar);")
8. Para el layout/grilla del formulario: `set_webform_content` (objectName, content: GxMultiForm XML) —
   NUNCA `set_part_content` con partName "WebFormPart" ni "SourcePart" (WebPanel no tiene SourcePart): GeneXus la rechaza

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

### Orden de ejecución de eventos
1. `Start`
2. `Refresh` → `<grid>.Refresh`
3. `Load` → `<grid>.Load` (una ejecución por fila)
4. Eventos de usuario: `Enter`, botones, control events
