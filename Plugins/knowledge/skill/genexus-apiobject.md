<!-- skill -->
# API Object — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un API Object"
- "expón este servicio como API" (crear API Object)

Para consumir un servicio HTTP externo ("llama a este endpoint", "integra con esta API externa") usa el caso HttpClient, no un API Object.

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-apiobject-rag.md`

## Secuencia de herramientas

### Caso: Crear un API Object (expone servicios que delegan en objetos invocables)
1. `check_object_exists` (objectName, objectType="API") → verificar que no exista
2. `create_object` (objectName, objectType="API", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `add_variable` (objectName, objectType="API", variableName="RestCode", dataType="Numeric", length=3, description="Código HTTP de la respuesta", columnTitle="Código")
4. `set_part_content` (objectName, objectType="API", partName="ServiceGroupSourcePart", content) → cada servicio: anotaciones, firma `in:`/`out:` y `=> Implementacion(args);`
5. Las implementaciones (Procedures, Data Providers) se crean aparte.

### Caso: Consumir un servicio HTTP externo (NO es un API Object)
Un API Object no llama servicios externos. La llamada HTTP se hace en un Procedure con el tipo extendido `HttpClient` (documentación oficial de GeneXus). No hay tool específica en GxBrain para ese patrón: créalo con `create_object` (objectType="Procedure") y `set_part_content`, y confirma la sintaxis en la KB antes de dar el código como definitivo.

### Caso: Agregar un servicio a un API Object existente
1. `check_object_exists` (objectName, objectType="API")
2. Ninguna tool lee `ServiceGroupSourcePart`: pide al usuario el contenido actual completo (paso 5 lo reemplaza entero)
3. `get_variables_part` → verificar variables disponibles (`RestCode`, `RestMethod`)
4. Si faltan variables: `add_variable` (objectType="API")
5. `set_part_content` (partName="ServiceGroupSourcePart") → agregar el servicio respetando los existentes

### Caso: Verificar y corregir un API Object incompleto
1. `check_object_exists` (objectName, objectType="API")
2. Ninguna tool lee `ServiceGroupSourcePart`: pide al usuario los servicios definidos
3. `get_variables_part` → verificar que `RestCode` esté declarado
4. Identificar servicios sin `[Description]` o con una implementación inexistente
5. `set_part_content` (partName="ServiceGroupSourcePart") → completar lo que falte

## Restricciones críticas
- Un API Object delega: no usa `For Each`, `New`, `Delete`, `Commit` ni `Rollback` (ver RAG)
- `[Description]` es obligatoria si el API Object se incluye en un MCP Server; recomendada siempre
- Un servicio usa una sola llamada de implementación con todos los argumentos explícitos
- La firma del servicio debe coincidir con los `parm` de la implementación
- Un API Object no puede ser destino de una URLRewrite
