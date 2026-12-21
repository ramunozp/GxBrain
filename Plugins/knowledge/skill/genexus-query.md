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
1. `check_object_exists` (objectName, objectType: "Query") → si existe, pasar al caso Consultar
2. `list_objects_by_type` (objectType: "Transaction") → verificar que las tablas referenciadas existen en la KB
3. `create_object` (objectName, objectType: "Query", description); si debe ir en una carpeta/módulo: `move_object_to_folder` (objectName, objectType: "Query", targetFolder)
4. La definición (SELECT/atributos/filtros) NO es editable vía tools: Query no tiene parts (`set_part_content` y `get_source_part` no aplican). Informar al usuario que la definición se completa en el editor de Query del IDE de GeneXus

### Caso: Consultar Query existente
1. `check_object_exists` (objectName, objectType: "Query") → confirmar existencia
2. `get_object_properties` (objectName, objectType: "Query") → leer propiedades (la definición no se lee ni se modifica vía tools; solo propiedades con `update_object_property` (objectName, objectType, propertyName, propertyValue))

### Caso: Mover Query a carpeta/módulo
1. `check_object_exists` (objectName, objectType: "Query")
2. `move_object_to_folder` (objectName, objectType: "Query", targetFolder)

## Restricciones críticas
- La Query debe tener SELECT válido — sin consulta no es válida (R1)
- Siempre incluir cláusula WHERE — sin filtro en tablas grandes genera timeout (R2)
- Alias descriptivos en todos los campos calculados — evitar columnas sin nombre (R3)
- Las tablas referenciadas deben existir en la KB — usar atributos de KB, no columnas físicas (R4)
- Preferir DataProvider sobre Query cuando se necesite lógica (If/Else, llamadas a Procedures)
- No admite subconsultas complejas — para eso usar DataProvider + For Each
