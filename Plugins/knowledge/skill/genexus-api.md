<!-- skill -->
# API REST — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un servicio REST"
- "expone este Procedure como API"
- "crea un endpoint /api/..."
- "necesito un GET/POST/PUT/DELETE"
- "crea un API Object"
- "expone como WebService REST"
- "genera el ServiceGroupSourcePart"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-api-rag.md`

## Secuencia de herramientas

### Caso: Crear un nuevo Procedure REST desde cero
1. `check_object_exists` (objectName, objectType="Procedure") → verificar que no exista
2. `create_object` (objectName, objectType="Procedure", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `add_variable` (objectName, variableName="RestCode", dataType, description, columnTitle) → agregar `&RestCode` (Numeric)
4. Según la operación: `add_variable` para parámetros de entrada/salida; `add_sdt_variable` si hay SDTs
5. `set_part_content` (objectName, objectType="Procedure", partName="SourcePart", content) → escribir código con `[RestPath]`, `[Description]`, `[SecurityLevel]`, lógica y `&RestCode`

### Caso: Exponer un Procedure existente como REST
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_object_properties` → revisar si ya tiene propiedades REST
3. `update_object_property` (objectName, propertyName="ExposeAsWebService", propertyValue="True")
4. `update_object_property` (objectName, propertyName="WebServiceProtocol", propertyValue="REST")
5. `get_source_part` → revisar si ya declara `&RestCode`
6. Si falta `&RestCode`: `add_variable` + `set_part_content` (partName="SourcePart") para agregar asignación

### Caso: Crear API Object tipo ServiceGroup
1. `check_object_exists` (objectName, objectType="API") → verificar que no exista
2. `create_object` (objectName, objectType="API", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `set_part_content` (objectName, objectType="API", partName="ServiceGroupSourcePart", content) → escribir definición de métodos con rutas y verbos HTTP
4. Validar que cada método declare `&RestCode` y `[Description]`

## Restricciones críticas
- `&RestCode` debe asignarse en TODOS los caminos de ejecución — un camino sin `&RestCode` retorna código 0
- `[RestPath("/api/...")]` es obligatorio — sin él el Procedure no es accesible como servicio
- `[Description("...")]` requerido para generación automática de documentación OpenAPI
- Códigos HTTP deben ser semánticamente correctos: 201 para creaciones, no 200
- Operaciones de escritura requieren `[SecurityPermission]`
