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
2. `create_object` (name, type: "UserControl", description)
3. `get_object_context` → confirmar creación

> **Nota:** El archivo `.control` (XML con propiedades/eventos/scripts) se crea y edita fuera de la KB, en el directorio del proyecto. No es editable vía MCP tools.

### Caso: Listar UserControls disponibles en la KB
1. `list_objects_by_type` (objectType: "UserControl") → listar todos los UCs en la KB

### Caso: Usar UserControl en un WebPanel
1. `check_object_exists` (objectName: nombre del WebPanel, objectType: "WebPanel")
2. `check_object_exists` (objectName: nombre del UC, objectType: "UserControl") → confirmar que existe
3. `get_events_part` (objectName: nombre del WebPanel) → leer eventos actuales
4. Agregar código de inicialización del UC en el evento Start o Load
5. `set_part_content` (objectName, partName: "EventsPart", content: código actualizado)

## Validación obligatoria
Aplicar `knowledge/standards/usercontrol_standard.md`:
- Fase Red antes de referenciar el UC en código GeneXus
- Verificar que el UC existe en la KB antes de usarlo en cualquier objeto visual

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | El archivo `.control` no es editable vía MCP — solo la referencia en la KB |
| R2 | Siempre verificar existencia del UC con `check_object_exists` antes de referenciarlo |
| R3 | Los scripts JS del UC se ubican fuera de la KB — no se pueden cargar/editar vía MCP |
| R4 | UserControl solo aplica para WebPanel y WebComponent (no Panel nativo) |
