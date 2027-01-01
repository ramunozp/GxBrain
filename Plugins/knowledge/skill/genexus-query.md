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
3. `create_object` no admite el tipo Query (ver el skill de gxtools, lista de tipos). Informar al usuario que la Query se crea en el IDE de GeneXus; luego, con las tools, mover o consultar sus propiedades
4. La definición (expresiones, `#Parameters`, `#Filters`, `#Orders`) NO es editable vía tools: Query no tiene parts (`set_part_content` y `get_source_part` no aplican). Informar al usuario que la definición se completa en el editor de Query del IDE de GeneXus

### Caso: Consultar Query existente
1. `check_object_exists` (objectName, objectType: "Query") → confirmar existencia
2. `get_object_properties` (objectName, objectType: "Query") → leer propiedades (la definición no se lee ni se modifica vía tools; solo propiedades con `update_object_property` (objectName, objectType, propertyName, propertyValue))

### Caso: Mover Query a carpeta/módulo
1. `check_object_exists` (objectName, objectType: "Query")
2. `move_object_to_folder` (objectName, objectType: "Query", targetFolder)

## Restricciones críticas
- La Query necesita al menos una expresión; sin expresiones no es válida (R1)
- Alias descriptivos en todos los campos calculados — evitar columnas sin nombre (R3)
- Los atributos usados deben existir en Transactions de la KB, no columnas físicas (R4)
- Preferir DataProvider sobre Query cuando se necesite lógica (If/Else, llamadas a Procedures)

Fuente: referencia de GeneXus 18, objeto Query.
