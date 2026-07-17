<!-- skill -->
# Dashboard — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un dashboard / panel de indicadores / panel de KPIs
- Agregar un Dashboard a la KB
- Modificar widgets de un Dashboard existente
- Agregar charts, KPIs o grids a un panel visual
- Configurar fuentes de datos para widgets

## RAG de referencia
`knowledge/rag/genexus-dashboard-rag.md`

## Secuencia de herramientas

### Caso: Crear Dashboard nuevo
1. `check_object_exists` (name, type: Dashboard) — abortar si ya existe
2. `create_object` (name, type: Dashboard, folder)
3. `update_object_property` — configurar Name y Description
4. `update_object_property` — configurar widget DataSource por cada widget requerido

### Caso: Modificar Dashboard existente
1. `check_object_exists` (name, type: Dashboard) — confirmar existencia
2. `get_object_properties` — leer configuración actual
3. `update_object_property` — actualizar propiedades de widgets o filtros

## Validación obligatoria
`knowledge/standards/dashboard_standard.md`

### Checklist antes de confirmar
- [ ] Al menos un widget definido (R1 — ERROR si falta)
- [ ] Cada widget tiene DataSource asignado (R2 — ERROR si falta)
- [ ] Charts tienen tipo válido: pie, bar, line, area, column (R4 — ERROR si inválido)
- [ ] Filtros globales referencian atributos existentes en KB (R5 — ERROR si no)
- [ ] KPIs con formato de valor definido (R3 — WARNING si falta)

## Restricciones críticas
- Dashboard NO tiene SourcePart, EventsPart, RulesPart ni VariablesPart
- Configuración exclusivamente vía propiedades visuales y DataSource
- DataSource de cada widget debe ser un objeto existente en la KB (Query, DataProvider, SDT)
- Widget sin posición en el layout no se renderiza (R6)
