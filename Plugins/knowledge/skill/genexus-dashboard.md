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
2. `create_object` no admite el tipo Dashboard. Pedir al usuario que lo cree en el IDE de GeneXus y continuar cuando exista
3. `get_object_properties` (objectName, objectType: Dashboard) — leer las propiedades que expone el objeto
4. `update_object_property` (objectName, propertyName, propertyValue) — solo con nombres de propiedad que devolvió el paso 3

### Caso: Modificar Dashboard existente
1. `check_object_exists` (objectName, objectType: Dashboard) — confirmar existencia
2. `get_object_properties` (objectName, objectType) — leer configuración actual
3. `update_object_property` (objectName, propertyName, propertyValue) — actualizar propiedades de widgets o filtros

## Restricciones críticas
- Dashboard NO tiene SourcePart, EventsPart, RulesPart ni VariablesPart: solo se configura por propiedades.
- No inventar nombres de propiedades de widgets: usar los que devuelve `get_object_properties`.
- La sintaxis de widgets y filtros no está en la documentación de referencia: no escribirla como código.
