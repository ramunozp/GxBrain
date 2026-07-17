<!-- skill -->
# MasterPage — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea una MasterPage", "nuevo layout base"
- "agrega ContentPlaceHolder", "configura header/footer global"
- "asignar MasterPage a WebPanel", "modificar la MasterPage X"
- "inicializar menú en MasterPage", "estilos globales"

## RAG de referencia
`knowledge/rag/genexus-masterpage-rag.md`

## Secuencia de herramientas

### Caso: Crear MasterPage nueva
1. `check_object_exists` — verificar que no exista
2. `create_object` (name, type=MasterPage, folder)
3. `get_variables_part` — revisar variables del layout
4. `add_variable` — agregar variables globales (usuario, sesión, etc.)
5. `get_events_part` — verificar presencia de evento Start
6. `set_part_content` (events) — escribir Start con inicialización de menú/sesión
7. `get_rules_part` — verificar reglas globales si aplica
8. `set_part_content` (rules) — definir reglas globales si corresponde

### Caso: Agregar evento a MasterPage existente
1. `check_object_exists`
2. `get_events_part` — leer eventos actuales
3. `add_event` — agregar evento SIN borrar los existentes

### Caso: Agregar variable global
1. `check_object_exists`
2. `get_variables_part`
3. `add_variable`

### Caso: Asignar MasterPage a WebPanel
1. `check_object_exists` (MasterPage)
2. `check_object_exists` (WebPanel destino)
3. `get_object_properties` (WebPanel)
4. `update_object_property` — asignar propiedad MasterPage al WebPanel

## Validación obligatoria
`knowledge/standards/masterpage_standard.md`

## Restricciones críticas
- R1: Debe tener al menos un `ContentPlaceHolder` — sin él las páginas hijas no pueden insertar contenido
- R2: Menús globales deben inicializarse en evento `Start` de la MasterPage (no en cada WebPanel hijo)
- El evento `Start` de la MasterPage se ejecuta ANTES que el del WebPanel hijo
- Usar `add_event` para agregar eventos; nunca `set_part_content` si ya hay eventos (pierde código)
