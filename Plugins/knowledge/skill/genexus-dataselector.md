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
2. `create_object` (objectName, objectType: "DataSelector", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. Por cada condición: `add_dataselector_condition` (objectName, condition, definedByAttribute opcional). Las condiciones no van en RulesPart.

### Caso: Modificar DataSelector existente

1. `check_object_exists` → confirmar existencia
2. Agregar condiciones con `add_dataselector_condition`. No hay tool para leer ni quitar condiciones: si hace falta cambiar una existente, decirlo al usuario y no reescribir la parte a ciegas.

### Caso: Aplicar DataSelector desde un Procedure existente

1. `check_object_exists` (objectName: nombre del Procedure, objectType: "Procedure") → confirmar existencia
2. `check_object_exists` (objectName: nombre del DataSelector, objectType: "DataSelector") → confirmar que el DS existe
3. `get_source_part` → leer source actual del Procedure
4. Agregar el uso en el For Each: `For Each Cliente Using NombreDS() ... EndFor`
5. `set_part_content` (objectName, objectType: "Procedure", partName: "SourcePart", content) → escribir source actualizado

Uso equivalente: DataProvider con `Cliente Using NombreDS() { ... }`, y agregados con `Average(Atributo, NombreDS(), 0)`.

### Naming obligatorio
- Nombre descriptivo con patrón NombrePluralCondicion: `ClientesActivos`, `PedidosPendientes`
- NUNCA nombres genéricos: `Filtro1`, `Selector`
