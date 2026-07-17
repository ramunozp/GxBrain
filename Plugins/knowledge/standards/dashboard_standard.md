# Dashboard Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-dashboard-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Dashboard debe tener al menos un widget (chart, KPI, grid) | ERROR | Sin widgets no tiene contenido visual |
| R2 | Cada widget debe tener una fuente de datos definida (DataProvider, Query, SDT) | ERROR | Widget sin fuente no puede mostrar datos |
| R3 | Los KPIs deben tener formato de valor definido | WARNING | KPI sin formato muestra valor generico |
| R4 | Los charts deben tener tipo de grafico valido (pie, bar, line, area, column) | ERROR | Tipo invalido causa error en renderizado |
| R5 | Los filtros globales deben referenciar atributos existentes en la KB | ERROR | Filtro a atributo inexistente no funciona |
| R6 | No pueden existir widgets sin posicion en el layout | WARNING | Widget sin posicion no se renderiza |
| R7 | Las fuentes de datos deben tener parametros consistentes con los filtros | WARNING | Parametros de filtro que no existen en la fuente causan error |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta fuente de datos, inferir desde el nombre del widget | Widget sin source | Buscar objeto KB con nombre similar (Query/DP/SDT) |
| C2 | Si KPI no tiene formato, asignar formato numerico por defecto | KPI sin format | Agregar `Format = #,##0.00` |
| C3 | Si widget no tiene posicion, asignar posicion auto en grid | Widget sin posicion | Calcular siguiente posicion disponible en el layout |
| C4 | Si chart tiene tipo invalido, cambiar a `column` (default seguro) | Chart type invalido | Reemplazar por `column` con log de advertencia |

## Referencias
- Subagente: `gx-dashboard-expert`
- RAG relacionado: `knowledge/skill/genexus-dashboards.md`
- Constitution: `knowledge/constitution.md`
