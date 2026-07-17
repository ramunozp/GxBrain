<!-- skill -->
# ExternalObject — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un ExternalObject para integrar..."
- "expone la librería [nombre] a GeneXus"
- "necesito acceder al SDK de [servicio] desde GeneXus"
- "agrega método/propiedad/evento al ExternalObject [nombre]"
- "verifica si el ExternalObject [nombre] existe"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-externalobject-rag.md`

## Secuencia de herramientas

### Caso: Crear ExternalObject nuevo
1. `check_object_exists` (objectName, objectType: "ExternalObject") → verificar que no exista
2. `create_object` (name, type: "ExternalObject", description)
3. `set_part_content` (objectName, partName: "SourcePart", content: declaración de métodos/propiedades/eventos)
4. Confirmar al usuario la estructura creada

### Caso: Agregar método a ExternalObject existente
1. `check_object_exists` (objectName, objectType: "ExternalObject") → confirmar existencia
2. `get_source_part` (objectName) → leer estructura actual
3. Agregar declaración del nuevo método al contenido existente
4. `set_part_content` (objectName, partName: "SourcePart", content: estructura actualizada)

### Caso: Verificar ExternalObject existente
1. `check_object_exists` (objectName, objectType: "ExternalObject")
2. `get_source_part` (objectName) → leer métodos, propiedades y eventos definidos

### Caso: Listar ExternalObjects en la KB
1. `list_objects_by_type` (objectType: "ExternalObject")

## Validación obligatoria
Aplicar `knowledge/standards/externalobject_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Tipos de parámetros deben ser compatibles con GeneXus |
| R2 | Documentar la librería/SDK de origen en la descripción del objeto |
| R3 | `set_part_content` reemplaza TODO el SourcePart — leer antes de escribir para no perder métodos existentes |
| R4 | Operaciones largas (red, I/O) deben definirse como métodos asíncronos |
