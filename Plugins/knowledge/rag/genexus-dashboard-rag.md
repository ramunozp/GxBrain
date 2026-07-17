<!-- creado por RAMP -->
# Dashboard RAG — GeneXus

## ¿Qué es un Dashboard?
Visualizacion de KPIs mediante widgets configurables.

## Sintaxis
Dashboard Name
    Widget
        Type = Chart
        ChartType = Bar
        DataSource = "Query1"
        Position = "top-left"
    EndWidget
    Widget
        Type = KPI
        DataSource = "DataProvider1"
    EndWidget
    Filter
        Field = "Periodo"
        Type = DateRange
    EndFilter

## Partes del objeto
- Sin SourcePart, sin EventsPart, sin RulesPart, sin VariablesPart
- Configuracion via propiedades visuales (Name, Description)

## Widget types
Chart, KPI, Grid, Map, HTML

## Buenas practicas
- Widgets con DataSource definido
- Filtros para interactividad
- Layout responsive con Position
