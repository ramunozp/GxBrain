<!-- skill -->
# MasterPage — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea una MasterPage", "nuevo layout base"
- "agrega ContentPlaceHolder", "configura header/footer global"
- "asignar MasterPage a WebPanel", "modificar la MasterPage X"
- "inicializar menú en MasterPage", "estilos globales"

Solo GeneXus 18: en GeneXus 16 no existen `create_masterpage` ni las MasterPage de este flujo.

## RAG de referencia
`knowledge/rag/genexus-masterpage-rag.md`

## Secuencia de herramientas

### Caso: Crear MasterPage nueva
1. `check_object_exists` (objectName, objectType="MasterPage") — verificar que no exista
2. `create_object` no crea MasterPage. Se crea con `create_masterpage` (xpzPath, brand), a partir de una plantilla XPZ; si hace falta, pide la ruta al usuario.
3. `get_variables_part` — revisar variables del layout
4. `add_variable` (objectName, variableName, dataType, length, description, columnTitle) — agregar variables globales (usuario, sesión, etc.)
5. `get_events_part` — verificar presencia de evento Start
6. `set_part_content` (objectName, objectType="MasterPage", partName="EventsPart", content) — escribir Start con inicialización de menú/sesión (solo si aún no hay eventos; si los hay, usar `add_event`)
7. `get_rules_part` — verificar reglas globales si aplica
8. `set_part_content` (objectName, objectType="MasterPage", partName="RulesPart", content) — definir reglas globales si corresponde (sobrescribe el part; para sumar una regla usar `add_rule` (objectName, objectType, rule))

### Caso: Agregar evento a MasterPage existente
1. `check_object_exists`
2. `get_events_part` — leer eventos actuales
3. `add_event` (objectName, objectType="MasterPage", eventName, eventCode) — agregar evento SIN borrar los existentes

### Caso: Agregar variable global
1. `check_object_exists`
2. `get_variables_part`
3. `add_variable` (objectName, variableName, dataType, length, description, columnTitle)

### Caso: Asignar MasterPage a WebPanel
1. `check_object_exists` (objectName, objectType="MasterPage")
2. `check_object_exists` (objectName, objectType="WebPanel") — WebPanel destino
3. `get_object_properties` (objectName, objectType="WebPanel")
4. `update_object_property` (objectName=<WebPanel>, objectType="WebPanel", propertyName="MasterPage", propertyValue=<nombre de la MasterPage>)

## Restricciones críticas
- R1: Debe tener al menos un `ContentPlaceHolder` (elemento `<contentholder>` en el layout) — sin él las páginas hijas no pueden insertar contenido
- R2: Menús globales deben inicializarse en evento `Start` de la MasterPage (no en cada WebPanel hijo)
- Orden de ejecución del `Start` de la MasterPage respecto del WebPanel hijo: no verificado; no lo afirmes.
- Usar `add_event` para agregar eventos; nunca `set_part_content` si ya hay eventos (pierde código)
