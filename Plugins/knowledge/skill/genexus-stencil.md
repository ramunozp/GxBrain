<!-- skill -->
# Stencil — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un Stencil", "nuevo control visual personalizado"
- "agrega propiedad a Stencil", "modifica el Stencil X"
- "control reutilizable con diseño propio", "Stencil responsivo"

## RAG de referencia
`knowledge/rag/genexus-stencil-rag.md`

## Secuencia de herramientas

### Caso: Crear Stencil nuevo
1. `check_object_exists` — verificar que no exista
2. No crees el Stencil con `create_object`: el tipo no está entre los que esa tool crea. Indica al usuario que lo cree en el IDE de GeneXus.
3. `get_object_properties` — revisar propiedades base del Stencil
4. `update_object_property` (propertyName, propertyValue) — configurar propiedades visuales y de comportamiento

### Caso: Consultar o modificar propiedad de Stencil existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property`

## Nota sobre partes del Stencil
Por MCP, el Stencil no tiene partes de código: `get_events_part`, `get_rules_part`, `set_part_content` y `add_event` no lo leen ni lo escriben. Sus eventos, variables, `Properties` y layout se editan en el IDE de GeneXus. Las herramientas MCP disponibles son `get_object_properties` y `update_object_property`.

## Restricciones críticas
- R1: Debe ser un control visual reutilizable — sin UI definida en el IDE no es un Stencil funcional
- R2: Las secciones `Rules` y `Conditions` no existen en un Stencil
- R3: Propiedades expuestas deben tener tipo definido — sin tipo no son vinculables desde el IDE
- R4: Úsalo en un Panel o WebPanel con `<stencil:Modulo.Nombre name="...">` en el layout
