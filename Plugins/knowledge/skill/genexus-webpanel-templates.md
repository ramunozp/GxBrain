<!-- skill -->
# WebPanel Templates — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea WebPanel de login"
- "crea un dashboard con KPIs"
- "crea una lista/tabla de [entidad]"
- "crea un formulario de [entidad]"
- "aplica template de login/listado/detalle a [nombre]"
- "WebPanel desde template..."
- "crea MasterPage con sidebar"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-webpanel-templates-rag.md`

## Secuencia de herramientas

### Caso: Crear WebPanel de Login
1. `check_object_exists` (objectName: "Login", objectType: "WebPanel") → verificar que no exista
2. `create_object` (objectName: "Login", objectType: "WebPanel", description: "Pantalla de inicio de sesión")
3. `add_variable` (objectName: "Login", variableName: "email", dataType: "VarChar", length: 100, description, columnTitle)
4. `add_variable` (objectName: "Login", variableName: "clave", dataType: "VarChar", length: 50, description, columnTitle)
5. `add_event` (objectName, eventName: "Start", eventCode) → verificar si ya está autenticado, redirigir si corresponde
6. `add_event` (objectName, eventName: "Ingresar", eventCode) → lógica de autenticación (GAM o custom)

### Caso: Crear WebPanel de listado de entidad
1. `check_object_exists` → verificar que no exista
2. `create_object` (objectName, objectType: "WebPanel", description)
3. `add_sdt_variable` (objectName, variableName, sdtName, isCollection: true, description) → colección de entidad
4. `add_variable` (objectName, variableName: "buscador", dataType: "VarChar", length: 50, description, columnTitle)
5. `add_event` (objectName, eventName: "Refresh", eventCode) → leer colección con ForEach y filtro
6. `add_event` (objectName, eventName: "Start", eventCode) → inicializar variables

### Caso: Crear formulario de creación/edición
1. `check_object_exists` → verificar que no exista
2. `create_object` (objectName, objectType: "WebPanel", description)
3. `add_variable` por cada campo del formulario
4. `add_variable` (objectName, variableName: "showError", dataType: "Boolean", description, columnTitle)
5. `add_variable` (objectName, variableName: "errorMsg", dataType: "VarChar", length: 200, description, columnTitle)
6. `add_event` (objectName, eventName: "Start", eventCode) → inicializar
7. `add_event` (objectName, eventName: "Guardar", eventCode) → validar + llamar Procedure de persistencia
8. `add_event` (objectName, eventName: "Volver", eventCode) → redirigir a listado

## Clases DSO estándar a usar

| Clase | Uso |
|-------|-----|
| `.page` | Contenedor principal |
| `.surface` | Tarjeta/bloque con sombra |
| `.page-header` | Barra superior con título |
| `.page-content` | Área scrolleable |
| `.btn-primary` | Acción principal |
| `.btn-ghost` | Cancelar / Volver |
| `.field` | Campo de entrada |
| `.field-error` | Error por campo |
| `.state-error` | Error global |
| `.state-empty` | Sin datos |
| `.state-loading` | Estado de carga |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Verificar que el objeto no exista antes de crear |
| R2 | Lógica de negocio en Procedures separados — no en eventos del WebPanel |
| R3 | Variables locales con prefijo `&v_` por convención |
