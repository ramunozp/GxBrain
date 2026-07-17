<!-- skill -->
# File Object — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un File Object para..."
- "agrega el archivo [nombre] a la KB"
- "necesito referenciar un archivo PDF/imagen/ZIP desde un Procedure"
- "verifica si el File [nombre] existe en la KB"
- "lista los archivos embebidos en la KB"
- "usa el File [nombre] en un Procedure"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-file-rag.md`

## Secuencia de herramientas

### Caso: Verificar si un File Object existe
1. `check_object_exists` (objectName, objectType: "File") → confirmar existencia
2. Si existe: `get_object_context` (objectName) → leer propiedades (FileName, MimeType, Description)

### Caso: Crear File Object nuevo en la KB
1. `check_object_exists` (objectName, objectType: "File") → verificar que no exista
2. `create_object` (name, type: "File", description)
3. `get_object_context` → confirmar creación

> **Nota:** El contenido binario del archivo (PDF, imagen, etc.) se importa en el IDE de GeneXus, no via MCP. El MCP solo gestiona la referencia del objeto File en la KB.

### Caso: Listar File Objects en la KB
1. `list_objects_by_type` (objectType: "File") → listar todos los archivos en la KB

### Caso: Usar un File Object en un Procedure
1. `check_object_exists` (objectName: nombre del Procedure, objectType: "Procedure")
2. `check_object_exists` (objectName: nombre del File, objectType: "File") → confirmar existencia
3. `get_variables_part` (objectName: nombre del Procedure) → verificar variables existentes
4. Si no hay variable tipo File: `add_variable` (variableName, type: "VarChar", length: 200) → para almacenar la ruta del archivo
5. `get_source_part` → leer código actual
6. Agregar lógica de carga del archivo (ver RAG para patrón de uso)
7. `set_part_content` (objectName, partName: "SourcePart", content: código actualizado)

## Validación obligatoria
Aplicar `knowledge/standards/file_standard.md`:
- Fase Red antes de referenciar el File en código

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | El binario del archivo no es editable vía MCP — solo la referencia en KB |
| R2 | Siempre verificar que el File existe con `check_object_exists` antes de referenciarlo |
| R3 | Usar forward slashes en rutas — nunca backslashes |
| R4 | Verificar Success() después de Load() antes de usar el archivo |
| R5 | Extensiones soportadas: pdf, jpg, png, docx, xlsx, zip, xml (consultar `get_object_context` para confirmar) |
