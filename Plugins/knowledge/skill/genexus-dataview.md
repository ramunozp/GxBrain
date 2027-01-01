<!-- skill -->
# DataView — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un DataView para acceder a..."
- "define una fuente de datos externa..."
- "necesito acceder a datos de [fuente externa] desde GeneXus"
- "verifica si el DataView [nombre] existe"
- "modifica el source del DataView [nombre]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-dataview-rag.md`

## Secuencia de herramientas

### Caso: Crear DataView nuevo
1. `check_object_exists` (objectName, objectType: "DataView") → verificar que no exista
2. `create_object` (objectName, objectType: "DataView", description)
3. `get_source_part` (objectName, objectType: "DataView") → puede venir vacío aunque el DataView tenga definición (la lectura y escritura de SourcePart en DataView no están verificadas). Después, `set_part_content` (objectName, objectType: "DataView", partName: "SourcePart", content: definición del DataView). La referencia define el objeto por atributos, `#Platforms`, `#Indexes` y `#Properties`; si la tool no acepta ese formato, informar al usuario y completar el objeto en el IDE
4. Confirmar al usuario la estructura creada

### Caso: Modificar DataView existente
1. `check_object_exists` (objectName, objectType: "DataView") → confirmar existencia
2. `get_source_part` (objectName, objectType: "DataView") → leer definición actual
3. Construir nuevo contenido con la fuente y campos actualizados
4. `set_part_content` (objectName, objectType: "DataView", partName: "SourcePart", content: definición actualizada)

### Caso: Verificar DataView existente
1. `check_object_exists` (objectName, objectType: "DataView") → confirmar existencia
2. `get_object_context` (objectName) → leer propiedades y descripción
3. `get_source_part` (objectName, objectType: "DataView") → leer definición de campos

### Caso: Listar DataViews en la KB
1. `list_objects_by_type` (objectType: "DataView") → listar todos los DataViews

| Regla | Descripción |
|-------|-------------|
| R1 | Verificar conectividad con la fuente externa antes de usar en producción |
| R2 | Tipos de campos deben ser compatibles con GeneXus (VarChar, Numeric, Date, etc.) |
| R3 | `set_part_content` reemplaza TODO el SourcePart — leer antes de escribir |
| R4 | Documentar la fuente de datos de origen en la descripción del objeto |
