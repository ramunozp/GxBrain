<!-- skill -->
# WebComponent — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un WebComponent", "agrega un componente reutilizable"
- "agrega parámetros a WebComponent", "agrega evento a WebComponent"
- "embeber componente en WebPanel", "usar WebComponent en Transaction"
- "modifica el WebComponent X"

## RAG de referencia
`knowledge/rag/genexus-webcomponent-rag.md`

## Secuencia de herramientas

> **Importante:** por MCP, WebComponent no tiene partes de código (`KbObjectPartRegistry`). `get_events_part`, `get_rules_part`, `get_variables_part`, `set_part_content` y `add_event` no lo leen ni lo escriben. Sus parámetros, variables y eventos se definen en el IDE de GeneXus. Confirma con `get_available_parts` (objectType: "WebComponent") antes de intentar cualquier cambio de partes.

### Caso: Crear WebComponent nuevo
`create_object` no crea WebComponent: ese tipo no está entre los que la tool crea. Indica al usuario que lo cree en el IDE.
1. `check_object_exists` — confirmar que existe antes de usarlo
2. `get_object_properties` — revisar propiedades

### Caso: Embeber WebComponent en un WebPanel
1. `check_object_exists` (WebComponent y WebPanel)
2. En el layout del WebPanel (GXML), agrega `<component controlName="NombreControl" webObject="<guid>-<Nombre>" />`, donde `webObject` referencia el WebComponent de la KB. Escribe el layout con `set_webform_content`.

## Restricciones críticas
- R1: Todo WebComponent debe tener parámetros `in:` o `out:` — sin parámetros no tiene interfaz
- R2: `parm()` va sin tipos (`out: &variable`); el tipo se declara en la variable
- R3: No acceder al host (WebPanel padre) directamente — desacoplar con parámetros y eventos
- Eventos de inicialización del WebComponent (p. ej. `Start`): no verificado por MCP; defínelos en el IDE.
