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
1. `check_object_exists` (objectName, objectType: Dashboard) — abortar si ya existe
2. `create_object` (objectName, objectType: Dashboard, description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `update_object_property` (objectName, propertyName, propertyValue) — configurar Description
4. `update_object_property` (objectName, propertyName, propertyValue) — configurar widget DataSource por cada widget requerido

### Caso: Modificar Dashboard existente
1. `check_object_exists` (objectName, objectType: Dashboard) — confirmar existencia
2. `get_object_properties` (objectName, objectType) — leer configuración actual
3. `update_object_property` (objectName, propertyName, propertyValue) — actualizar propiedades de widgets o filtros

## Restricciones críticas
- Dashboard NO tiene SourcePart, EventsPart, RulesPart ni VariablesPart
- Configuración exclusivamente vía propiedades visuales y DataSource
- DataSource de cada widget debe ser un objeto existente en la KB (Query, DataProvider, SDT)
- Widget sin posición en el layout no se renderiza (R6)
