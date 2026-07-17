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
2. `create_object` (name, type="Procedure", folder)
3. `add_variable` → agregar `&RestCode` (Numeric)
4. Según la operación: `add_variable` para parámetros de entrada/salida; `add_sdt_variable` si hay SDTs
5. `set_part_content` (part="SourcePart") → escribir código con `[RestPath]`, `[Description]`, `[SecurityLevel]`, lógica y `&RestCode`
6. Validar contra `knowledge/standards/rest_standard.md`

### Caso: Exponer un Procedure existente como REST
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_object_properties` → revisar si ya tiene propiedades REST
3. `update_object_property` (property="ExposeAsWebService", value="True")
4. `update_object_property` (property="WebServiceProtocol", value="REST")
5. `get_source_part` → revisar si ya declara `&RestCode`
6. Si falta `&RestCode`: `add_variable` + `set_part_content` para agregar asignación

### Caso: Crear API Object tipo ServiceGroup
1. `check_object_exists` (objectName, objectType="API") → verificar que no exista
2. `create_object` (name, type="API", folder)
3. `set_part_content` (part="ServiceGroupSourcePart") → escribir definición de métodos con rutas y verbos HTTP
4. Validar que cada método declare `&RestCode` y `[Description]`
5. Validar contra `knowledge/standards/rest_standard.md` y `knowledge/standards/apiobject_standard.md`

## Validación obligatoria
Aplicar `knowledge/standards/rest_standard.md`.

## Restricciones críticas
- `&RestCode` debe asignarse en TODOS los caminos de ejecución — un camino sin `&RestCode` retorna código 0
- `[RestPath("/api/...")]` es obligatorio — sin él el Procedure no es accesible como servicio
- `[Description("...")]` requerido para generación automática de documentación OpenAPI
- Códigos HTTP deben ser semánticamente correctos: 201 para creaciones, no 200
- Operaciones de escritura requieren `[SecurityPermission]` — ver `security_standard.md`
