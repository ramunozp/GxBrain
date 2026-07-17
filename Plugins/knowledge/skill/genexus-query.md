<!-- skill -->
# Query — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea una query..."
- "define una consulta SQL..."
- "quiero un reporte de..."
- "agrega filtro a la query..."
- "modifica la consulta..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-query-rag.md`

## Secuencia de herramientas

### Caso: Crear Query nueva
1. `check_object_exists` (objectName, objectType: "Query") → si existe, pasar al caso Modificar
2. `list_objects_by_type` (type: "Transaction") → verificar que las tablas referenciadas existen en la KB
3. `create_object` (name, type: "Query", folder)
4. `set_part_content` (objectName, partType: "Source", content: SELECT con WHERE y alias descriptivos)

### Caso: Modificar Query existente
1. `check_object_exists` (objectName, objectType: "Query") → confirmar existencia
2. `get_source_part` (objectName) → leer SourcePart actual
3. `set_part_content` (objectName, partType: "Source", content: contenido modificado)

### Caso: Mover Query a carpeta/módulo
1. `check_object_exists` (objectName, objectType: "Query")
2. `move_object_to_folder` (objectName, folderPath)

## Validación obligatoria
Aplicar `knowledge/standards/query_standard.md` antes de confirmar la operación.

## Restricciones críticas
- La Query debe tener SELECT válido — sin consulta no es válida (R1)
- Siempre incluir cláusula WHERE — sin filtro en tablas grandes genera timeout (R2)
- Alias descriptivos en todos los campos calculados — evitar columnas sin nombre (R3)
- Las tablas referenciadas deben existir en la KB — usar atributos de KB, no columnas físicas (R4)
- Preferir DataProvider sobre Query cuando se necesite lógica (If/Else, llamadas a Procedures)
- No admite subconsultas complejas — para eso usar DataProvider + For Each
