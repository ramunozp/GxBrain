<!-- skill -->
# Security — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega seguridad a este objeto"
- "protege este Procedure / WebPanel"
- "requiere autenticación para acceder"
- "agrega permiso GAM"
- "este endpoint no debería ser público"
- "configura SecurityLevel en..."
- "agrega SecurityPermission"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-security-rag.md`

## Secuencia de herramientas

### Caso: Configurar SecurityLevel en un Procedure o WebPanel
1. `check_object_exists` (objectName, objectType)
2. `get_object_properties` → revisar SecurityLevel actual
3. `update_object_property` (objectName, propertyName="SecurityLevel", propertyValue="Authentication" | "Authorization" | "None")
4. Si el nivel es Authorization: `update_object_property` (objectName, propertyName="SecurityPermissions", propertyValue="PERMISO_CORRESPONDIENTE") — el nombre `SecurityPermissions` no está verificado: confírmalo con `get_object_properties`

### Caso: Agregar verificación de permiso en código (Rules o Events)
1. `check_object_exists` (objectName, objectType)
2. `get_rules_part` → verificar si ya existe alguna regla de autorización
3. `get_events_part` → revisar si el evento Start ya verifica permisos
4. `set_part_content` (partName: "EventsPart" o "RulesPart") → agregar bloque de verificación en el evento correcto
5. Validar que la variable `&GAMSession` o `GAMUser` esté declarada en VariablesPart

### Caso: Agregar seguridad a un servicio de un API Object
En un API Object, `SecurityLevel` y `SecurityPermission` son anotaciones del servicio (no propiedades del objeto), dentro de `ServiceGroupSourcePart`. Valores de `SecurityLevel`: `None`, `Authentication`, `Authorization`.
1. `check_object_exists` (objectName, objectType="API")
2. Ninguna tool lee `ServiceGroupSourcePart`: pide al usuario el contenido actual completo, con las anotaciones de cada servicio (el paso 3 lo reemplaza entero)
3. `set_part_content` (partName="ServiceGroupSourcePart") → agregar a cada servicio, antes de su declaración: `[SecurityLevel(Authorization)]` y `[SecurityPermission("PERMISO")]`
4. `get_source_part` (objectName: el Procedure que implementa el servicio) → verificar que no asuma usuario anónimo

Los Procedures, WebPanels y Transactions no usan estas anotaciones: su nivel de seguridad es una propiedad del objeto (ver RAG GAM WebPanel; los nombres de propiedad se confirman en la KB).

## Restricciones críticas
- Nivel `None` solo para endpoints genuinamente públicos — nunca por omisión o conveniencia (en un API Object `None` es el valor por defecto)
- Procedures que modifican datos (INSERT/UPDATE/DELETE) deben tener mínimo `Authentication`
- Servicios de un API Object que escriben datos deben llevar `[SecurityLevel(Authorization)]` y `[SecurityPermission(...)]` si hay permiso GAM definido
- WebPanels administrativos deben usar `Authorization` + `SecurityPermissions`
- El standard exige documentar el rol GAM requerido en el objeto (regla R5)
