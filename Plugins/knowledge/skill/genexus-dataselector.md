<!-- skill -->
# DataSelector — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un DataSelector para..."
- "reutiliza este filtro en varios lugares..."
- "define criterios de selección reutilizables..."
- "el For Each necesita aplicar condiciones de otro DataSelector..."
- "modifica las condiciones del DataSelector..."
- "agrega un DataSelector al DataProvider..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-dataselector-rag.md`

## Secuencia de herramientas

### Caso: Crear DataSelector nuevo

1. `check_object_exists` (objectName, objectType: "DataSelector") → verificar que no exista
2. `create_object` (objectName, objectType: "DataSelector", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `get_rules_part` (objectName, objectType: "DataSelector") → verificar reglas actuales (condiciones Where/Order)
4. Construir contenido del source con condiciones Where y Order
5. `set_part_content` (objectName, objectType: "DataSelector", partName: "RulesPart", content: condiciones del DataSelector)

### Caso: Modificar DataSelector existente

1. `check_object_exists` → confirmar existencia
2. `get_rules_part` (objectName, objectType: "DataSelector") → leer condiciones actuales
3. Construir contenido actualizado con las condiciones modificadas
4. `set_part_content` (objectName, objectType: "DataSelector", partName: "RulesPart", content: condiciones actualizadas)

### Caso: Aplicar DataSelector desde un Procedure existente

1. `check_object_exists` (objectName: nombre del Procedure, objectType: "Procedure") → confirmar existencia
2. `check_object_exists` (objectName: nombre del DataSelector, objectType: "DataSelector") → confirmar que el DS existe
3. `get_source_part` → leer source actual del Procedure
4. Agregar uso del DataSelector en el For Each: `DataSelector NombreDS`
5. `set_part_content` (objectName, objectType: "Procedure", partName: "SourcePart", content) → escribir source actualizado

### Naming obligatorio
- Nombre descriptivo con patrón NombrePluralCondicion: `ClientesActivos`, `PedidosPendientes`
- NUNCA nombres genéricos: `Filtro1`, `Selector`
