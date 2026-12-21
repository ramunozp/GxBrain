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
2. `create_object` (objectName, objectType=Stencil, description) → carpeta: `move_object_to_folder` (targetFolder)
3. `get_object_properties` — revisar propiedades base del Stencil
4. `update_object_property` (propertyName, propertyValue) — configurar propiedades visuales y de comportamiento

### Caso: Consultar o modificar propiedad de Stencil existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property`

## Nota sobre partes del Stencil
El objeto Stencil **no tiene EventsPart, RulesPart ni VariablesPart modificables vía MCP**. Su interfaz visual, propiedades expuestas (`Properties`) y layout se configuran en el IDE de GeneXus. Las herramientas MCP disponibles son `get_object_properties` y `update_object_property`.

## Restricciones críticas
- R1: Debe ser un control visual reutilizable — sin UI definida en el IDE no es un Stencil funcional
- R2: El diseño debe ser responsivo — advertir si el usuario no incluye media queries
- R3: Propiedades expuestas deben tener tipo definido — sin tipo no son vinculables desde el IDE
- R4: Encapsulamiento obligatorio — el Stencil no debe depender del WebPanel padre directamente
