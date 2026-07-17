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
3. `update_object_property` (property="SecurityLevel", value="Authentication" | "Authorization")
4. Si Authorization: `update_object_property` (property="SecurityPermissions", value="<PERMISO>")
5. `get_events_part` → verificar que el evento Start no asuma usuario anónimo
6. Validar contra `knowledge/standards/security_standard.md`

### Caso: Agregar verificación de permisos en evento Start
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_variables_part` → verificar que `&GAMSession` esté declarada
3. Si falta: `add_sdt_variable` (name="GAMSession", sdtType="GeneXus.SD.AccessManager.Session")
4. `get_events_part` → leer el evento Start actual
5. `set_part_content` (part="EventsPart") → agregar bloque de verificación:
   - `If not &GAMSession.HasPermission("<PERMISO>")` → redirigir o mostrar error
6. Validar que el permiso requerido coincida con lo configurado en SecurityPermissions

### Caso: Crear WebPanel de Login con GAM
1. `check_object_exists` (objectName="Login", objectType="WebPanel") → verificar que no exista
2. `create_object` (name="Login", type="WebPanel", folder)
3. `add_sdt_variable` para `&GAMSession`, `&GAMError`
4. `add_variable` para `&Usuario` (VarChar(100)), `&Password` (VarChar(50))
5. `add_event` (eventName="Start") → agregar verificación si ya está autenticado → redirigir
6. `add_event` (eventName="Ingresar") → agregar lógica `&GAMSession.Login()`
7. Validar contra `knowledge/standards/security_standard.md`

### Caso: Agregar Logout a WebPanel existente
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_events_part` → verificar si ya existe evento de Salir/Logout
3. `add_event` (eventName="Salir") → agregar `GAMRepository.Logout()` + redirección a Login
4. Verificar que el botón de logout en el formulario referencie este evento

## Validación obligatoria
Aplicar `knowledge/standards/security_standard.md`.

## Restricciones críticas
- El evento `Start` es el lugar correcto para verificaciones iniciales de seguridad — no en otros eventos
- `SecurityLevel = None` solo para WebPanels genuinamente públicos (landing pages, login propio)
- Siempre llamar `GAMRepository.Logout()` o `&GAMSession.Logout()` al cerrar sesión — no solo redirigir
- La variable `&GAMSession` debe declararse como SDT tipo `GeneXus.SD.AccessManager.Session`
- WebPanels de administración requieren `Authorization` + `SecurityPermissions` — no solo `Authentication`
- Verificar permisos con `HasPermission()` antes de operaciones críticas, incluso si el SecurityLevel ya está configurado
