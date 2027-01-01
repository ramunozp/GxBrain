<!-- skill -->
# UserControl — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un UserControl..."
- "agrega un control personalizado UC..."
- "necesito un control UI personalizado..."
- "¿cómo integro un UserControl en un WebPanel?"
- "verifica si el UserControl X existe en la KB"
- "muestra los UserControls disponibles"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-usercontrol-rag.md`

## Secuencia de herramientas

### Caso: Verificar si un UserControl existe
1. `check_object_exists` (objectName, objectType: "UserControl") → confirmar existencia
2. Si existe: `get_object_context` (objectName) → leer propiedades y descripción del UC

### Caso: Crear UserControl nuevo en la KB
1. `check_object_exists` (objectName, objectType: "UserControl") → verificar que no exista
2. `create_object` (objectName, objectType: "UserControl", description)
3. `get_object_context` → confirmar creación

> **Nota:** Por MCP, un UserControl no tiene partes de código: su plantilla (`#UserControlScreenTemplate`), sus propiedades, eventos y scripts (`#UserControlProperties`) se editan en el IDE de GeneXus. Las tools solo crean, consultan y listan el objeto.

### Caso: Listar UserControls disponibles en la KB
1. `list_objects_by_type` (objectType: "UserControl") → listar todos los UCs en la KB

### Caso: Usar UserControl en un WebPanel
1. `check_object_exists` (objectName: nombre del WebPanel, objectType: "WebPanel")
2. `check_object_exists` (objectName: nombre del UC, objectType: "UserControl") → confirmar que existe
3. `get_events_part` (objectName: nombre del WebPanel) → leer eventos actuales
4. Agregar código de inicialización del UC en el evento Start o Load
5. `set_part_content` (objectName, objectType: "WebPanel", partName: "EventsPart", content: código actualizado) — o `add_event` si solo se agrega un evento

| Regla | Descripción |
|-------|-------------|
| R1 | La plantilla, propiedades y scripts del UC no se editan por MCP (no tiene partes de código) |
| R2 | Siempre verificar existencia del UC con `check_object_exists` antes de referenciarlo |
| R3 | Los scripts del UC viven en el objeto y se editan en el IDE |
| R4 | Se usa en interfaces web: en el layout de un WebPanel se referencia con el elemento `<ucw>` |
