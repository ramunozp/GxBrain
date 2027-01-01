<!-- creado por RAMP -->
# Dashboard RAG — GeneXus

## ¿Qué es un Dashboard?
Visualizacion de KPIs mediante widgets configurables.

## Sintaxis
La documentación de GeneXus 18 consultada no define la sintaxis de widgets ni de filtros, así que no se escriben bloques `Widget` ni `Filter`. Para conocer los nombres de propiedades, leer el objeto con `get_object_properties` y usar solo los que devuelva.

## Partes del objeto
- Sin SourcePart, EventsPart, RulesPart ni VariablesPart (según las tools).
- La configuración se hace por propiedades del objeto.

## Creación
La tool `create_object` no admite el tipo Dashboard. La creación se hace en el IDE de GeneXus; luego las tools leen y cambian propiedades.

Fuente: tools de GxBrain (`create_object`, tipos no soportados).
