<!-- skill -->
# Chameleon Components — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega el componente [nombre] de Chameleon a [WebPanel]"
- "usa ch-dialog en [Panel]"
- "agrega un grid Chameleon a [objeto]"
- "muestra notificaciones con Chameleon"
- "agrega ch-alert al WebPanel"
- "usa ch-smart-grid para la tabla de [entidad]"

## RAG de referencia
No hay RAG propio: la librería Chameleon (`@genexus/chameleon-controls-library`, construida con Stencil.js) se documenta en su repositorio oficial de GeneXus Labs. **Verificado**: es una librería de web components basada en Stencil y existen `ch-edit`, `ch-checkbox` y un combo (`ch-combo-box-render` en el paquete publicado). **No verificado**: las props/eventos de la tabla de mapeo de abajo y el resto de nombres de componentes; confirmarlos contra la versión instalada antes de usarlos.

## Secuencia de herramientas

### Caso: Agregar componente Chameleon a WebPanel/Panel existente
1. `check_object_exists` (objectName, objectType: "WebPanel" o "Panel") → confirmar existencia
2. `get_events_part` (objectName, objectType) → leer eventos actuales
3. Construir código de inicialización del componente en evento Start o Load
4. `set_part_content` (objectName, partName: "EventsPart", content: código actualizado)

### Caso: Agregar solo un evento nuevo de componente (sin tocar existentes)
1. `check_object_exists` → confirmar existencia
2. `add_event` (objectName, objectType, eventName, eventCode: código del evento del componente)

### Caso: Crear WebPanel nuevo con componente Chameleon
1. `check_object_exists` (objectName) → verificar que no exista
2. `create_object` (objectName, objectType: "WebPanel", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `add_variable` (objectName, variableName, dataType, description, columnTitle) para cada variable necesaria del componente
4. `add_event` (objectName, objectType: "WebPanel", eventName: "Start", eventCode: inicialización del componente)

## Mapeo GeneXus → Chameleon (selección principal)

| Control GeneXus | Componente Chameleon | Props principales (confirmar en la versión instalada) |
|----------------|----------------------|-------------------|
| Edit | ch-edit | value, disabled, placeholder, type |
| Edit password | ch-edit type=password | value, disabled |
| Combo | ch-combo-box | options, value, filterable |
| CheckBox | ch-checkbox | checked, disabled |
| Grid | ch-gx-grid / ch-smart-grid | data, columns, pageSize |
| Tab | ch-tab | tabs, activeTab |
| Dialog / Popup | ch-dialog | open, title, closable, size |
| Progress Bar | ch-progress | value, max, variant |
| Alert | ch-alert | type (success/error/warning/info), closable |
| Sidebar | ch-sidebar | open, position |
| Tooltip | ch-tooltip | content, position, trigger |
| QR | ch-qr | value, size |
| Rating | ch-rating | value, max, disabled |
| Slider | ch-slider | min, max, value, step |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Verificar que el objeto existe antes de modificarlo |
| R2 | `set_part_content` reemplaza TODO EventsPart — leer `get_events_part` antes de escribir |
| R3 | Usar `add_event` si solo se agrega un evento nuevo sin modificar existentes |
| R4 | Confirmar al usuario qué componente se agregó y en qué parte del objeto |
