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

### Caso: Crear WebComponent nuevo
1. `check_object_exists` — verificar que no exista ya
2. `create_object` (name, type=WebComponent, folder)
3. `get_variables_part` — revisar variables actuales
4. `add_variable` o `add_sdt_variable` — agregar variables necesarias
5. `get_events_part` — verificar si existe evento Start
6. `set_part_content` — escribir EventsPart con Start + eventos personalizados
7. `get_rules_part` — revisar reglas si aplica parámetros Parm
8. `set_part_content` (rules) — definir Parm in/out con tipos explícitos

### Caso: Agregar evento a WebComponent existente
1. `check_object_exists` — confirmar existencia
2. `get_events_part` — leer eventos actuales
3. `add_event` — agregar evento SIN borrar los existentes

### Caso: Agregar variable a WebComponent existente
1. `check_object_exists`
2. `get_variables_part` — leer variables actuales
3. `add_variable` (primitiva) o `add_sdt_variable` (SDT)

### Caso: Modificar parámetros Parm (in/out)
1. `check_object_exists`
2. `get_rules_part` — leer RulesPart actual
3. `set_part_content` (rules) — reescribir con nuevas definiciones Parm

## Validación obligatoria
`knowledge/standards/webcomponent_standard.md`

## Restricciones críticas
- R1: Todo WebComponent debe tener parámetros `in:` o `out:` — sin parámetros no tiene interfaz
- R2: Parámetros `out:` deben tener tipo explícito: `out:&variable (Tipo)`
- R3: Debe existir evento `Start` — agregarlo si falta
- R4: No acceder al host (WebPanel padre) directamente — desacoplar con parámetros y eventos
- Usar `add_event` para agregar eventos; nunca `set_part_content` si ya hay eventos (pierde código)
