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
2. `create_object` (objectName, objectType: "ExternalObject", description)
3. `add_external_method` (objectName, methodName, returnType, length, isCollection, description, externalType) → por cada método. El ExternalObject solo tiene `EXOStructurePart` (no `SourcePart`; `set_part_content` no lo soporta)
4. Confirmar al usuario la estructura creada

### Caso: Agregar método a ExternalObject existente
1. `check_object_exists` (objectName, objectType: "ExternalObject") → confirmar existencia
2. `get_object_context` (objectName, objectType: "ExternalObject") → leer estructura actual
3. `add_external_method` (objectName, methodName, returnType, length, isCollection, description, externalType) → agregar el nuevo método sin tocar los existentes

### Caso: Verificar ExternalObject existente
1. `check_object_exists` (objectName, objectType: "ExternalObject")
2. `get_object_context` (objectName, objectType: "ExternalObject") → leer métodos, propiedades y eventos definidos

### Caso: Listar ExternalObjects en la KB
1. `list_objects_by_type` (objectType: "ExternalObject")

| Regla | Descripción |
|-------|-------------|
| R1 | Tipos de parámetros deben ser compatibles con GeneXus |
| R2 | Documentar la librería/SDK de origen en la descripción del objeto |
| R3 | Agregar métodos con `add_external_method` (no existe `SourcePart` en ExternalObject) — no usar `set_part_content` |
| R4 | Operaciones largas (red, I/O) deben definirse como métodos asíncronos |
