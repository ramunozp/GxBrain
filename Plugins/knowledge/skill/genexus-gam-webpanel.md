<!-- skill -->
# GAM + WebPanel — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega autenticación GAM a este WebPanel"
- "el WebPanel requiere login"
- "protege este panel con GAM"
- "agrega verificación de permisos en el Start"
- "crea el WebPanel de login con GAM"
- "agrega logout"
- "verifica si el usuario tiene permiso para..."
- "redirige si no está autenticado"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-gam-webpanel-rag.md`

## Secuencia de herramientas

### Caso: Configurar SecurityLevel en WebPanel existente
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_object_properties` → revisar SecurityLevel actual
3. `update_object_property` (objectName, objectType="WebPanel", propertyName="SecurityLevel", propertyValue="Authentication" | "Authorization")
4. Si Authorization: `update_object_property` (objectName, objectType="WebPanel", propertyName="SecurityPermissions", propertyValue="<PERMISO>") — el nombre de la propiedad no está verificado en la referencia; confírmalo en la KB antes de escribirlo
5. `get_events_part` → verificar que el evento Start no asuma usuario anónimo

### Caso: Agregar verificación de permisos en evento Start
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_variables_part` → verificar que `&GAMSession` esté declarada
3. Si falta: `add_sdt_variable` (objectName, variableName="GAMSession", sdtName="GAMSession", description) — `GAMSession` es un External Object de GAM; si el nombre no enlaza, confirma el módulo en la KB
4. `get_events_part` → leer el evento Start actual
5. `set_part_content` (objectName, objectType="WebPanel", partName="EventsPart", content=<eventos completos con el Start modificado; sobrescribe el part, conservar los eventos leídos en el paso 4>) → agregar bloque de verificación:
   - `If not &GAMSession.HasPermission("<PERMISO>")` → redirigir o mostrar error
6. Validar que el permiso requerido coincida con lo configurado en SecurityPermissions

### Caso: Crear WebPanel de Login con GAM
1. `check_object_exists` (objectName="Login", objectType="WebPanel") → verificar que no exista
2. `create_object` (objectName="Login", objectType="WebPanel", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `add_sdt_variable` (objectName, variableName, sdtName, sdtModule, description) para `&GAMSession`, `&GAMError`
4. `add_variable` (objectName, variableName, dataType, length, description, columnTitle) para `&Usuario` (VarChar(100)), `&Password` (VarChar(50))
5. `add_event` (objectName, objectType="WebPanel", eventName="Start", eventCode=<verificación: si ya está autenticado → redirigir>)
6. `add_event` (objectName, objectType="WebPanel", eventName="Ingresar", eventCode=<lógica `&GAMSession.Login()`>)

### Caso: Agregar Logout a WebPanel existente
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_events_part` → verificar si ya existe evento de Salir/Logout
3. `add_event` (objectName, objectType="WebPanel", eventName="Salir", eventCode=<`GAMRepository.Logout()` + redirección a Login>)
4. Verificar que el botón de logout en el formulario referencie este evento

## Restricciones críticas
- El evento `Start` es el lugar correcto para verificaciones iniciales de seguridad — no en otros eventos
- `SecurityLevel = None` solo para WebPanels genuinamente públicos (landing pages, login propio)
- Siempre llamar `GAMRepository.Logout()` o `&GAMSession.Logout()` al cerrar sesión — no solo redirigir
- La variable `&GAMSession` se declara con `add_sdt_variable` y `sdtName="GAMSession"`
- WebPanels de administración requieren `Authorization` + `SecurityPermissions` — no solo `Authentication`
- Verificar permisos con `HasPermission()` antes de operaciones críticas, incluso si el SecurityLevel ya está configurado
