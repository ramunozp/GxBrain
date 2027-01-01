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

### Caso: Crear un servicio REST nuevo (forma recomendada: API Object)
1. `check_object_exists` (objectName, objectType="API") → verificar que no exista
2. `create_object` (objectName, objectType="API", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `add_variable` (objectName, objectType="API", variableName="RestCode", dataType="Numeric", length=3, description="Código HTTP de la respuesta", columnTitle="Código") → `RestCode` existe solo en objetos API
4. `set_part_content` (objectName, objectType="API", partName="ServiceGroupSourcePart", content) → definir cada servicio: anotaciones, firma y la llamada a la implementación, por ejemplo `[Description("...")] [RestMethod(GET)] [RestPath('/clientes/{&Id}')] ObtenerCliente(in: &Id, out: &Cliente) => ObtenerClienteImpl(&Id, &Cliente);`
5. Si el servicio lo implementa un Procedure, ese Procedure se crea aparte con `parm(in: ..., out: ...)` y no tiene anotaciones REST.

### Caso: Exponer un Procedure existente como servicio web (solo si el usuario lo pide)
La forma recomendada es un API Object (caso anterior). Exponer un Procedure directamente usa propiedades cuyos nombres no están verificados en GeneXus 18 (`ExposeAsWebService`, `WebServiceProtocol`); confírmalos en la KB antes de escribirlos.
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_object_properties` → revisar si ya tiene propiedades de servicio web
3. `get_source_part` → revisar la firma `parm` y si la lógica asigna el código HTTP

### Caso: Crear API Object tipo ServiceGroup
1. `check_object_exists` (objectName, objectType="API") → verificar que no exista
2. `create_object` (objectName, objectType="API", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `set_part_content` (objectName, objectType="API", partName="ServiceGroupSourcePart", content) → escribir definición de métodos con rutas y verbos HTTP
4. Validar que cada método declare `&RestCode` y `[Description]`

## Restricciones críticas
- `RestCode` existe solo en objetos API (variable de servicio); no lo declares en Procedures ni Transactions.
- `[RestPath]` por defecto toma el nombre del servicio; ponla cuando la ruta deba ser otra (`{&var}` para parámetros).
- `[Description("...")]` es obligatoria si el API Object está incluido en un MCP Server; recomendada siempre.
- Códigos HTTP semánticamente correctos: 201 para creaciones, no 200. Asigna `RestCode` en todos los caminos (valor por defecto no verificado).
- Operaciones de escritura: `[SecurityLevel(Authentication)]` como mínimo; `[SecurityPermission("...")]` si hay permiso GAM (ver `genexus-security`).
- Un API Object delega en objetos invocables: no tiene `For Each`, `New`, `Delete` ni `Commit` (ver RAG de API Object).
