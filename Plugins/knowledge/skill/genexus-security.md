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
3. `update_object_property` (property="SecurityLevel", value="Authentication" | "Authorization" | "None")
4. Si el nivel es Authorization: `update_object_property` (property="SecurityPermissions", value="PERMISO_CORRESPONDIENTE")
5. Validar contra `knowledge/standards/security_standard.md`

### Caso: Agregar verificación de permiso en código (Rules o Events)
1. `check_object_exists` (objectName, objectType)
2. `get_rules_part` → verificar si ya existe alguna regla de autorización
3. `get_events_part` → revisar si el evento Start ya verifica permisos
4. `set_part_content` → agregar bloque de verificación en el evento correcto
5. Validar que la variable `&GAMSession` o `GAMUser` esté declarada en VariablesPart

### Caso: Agregar [SecurityPermission] a un API Object (Procedure REST)
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_object_properties` → revisar propiedades actuales
3. `update_object_property` (property="SecurityLevel", value="Authorization")
4. `update_object_property` (property="SecurityPermissions", value="<PERMISO>")
5. `get_source_part` → verificar que el código no asuma usuario anónimo

## Validación obligatoria
Aplicar `knowledge/standards/security_standard.md`.

## Restricciones críticas
- `[SecurityLevel(None)]` solo para endpoints genuinamente públicos — nunca por omisión o conveniencia
- Procedures que modifican datos (INSERT/UPDATE/DELETE) deben tener mínimo `Authentication`
- API Objects deben tener `SecurityPermission` definido — sin él cualquiera puede consumirlos
- WebPanels administrativos deben usar `Authorization` + `SecurityPermissions`
- El standard exige documentar el rol GAM requerido en el objeto (regla R5)
