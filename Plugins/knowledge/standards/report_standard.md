# Report Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-report-expert`
> Basado en el runtime real de reporting-controls-library (Stencil components)
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Report debe tener al menos un PrintBlock o Band definido | ERROR | Sin bands no hay estructura de impresion |
| R2 | Las bands deben tener orden jerarquico (Title, Header, Detail, Footer, Summary) | WARNING | El orden incorrecto produce reportes mal formateados |
| R3 | Las referencias a atributos en bands deben existir en la KB | ERROR | Atributo inexistente causa error en tiempo de ejecucion |
| R4 | Los query bindings deben referenciar DataSelectors o Queries existentes | ERROR | Binding a objeto inexistente rompe la consulta |
| R5 | El formato de las celdas debe ser coherente con el tipo de atributo | WARNING | Numeric no puede tener formato de fecha |
| R6 | Las condiciones de filtro deben usar atributos indexados | WARNING | Filtros sobre columnas no indexadas degradan performance |
| R7 | Los parametros de Query deben tener valores por defecto | WARNING | Parametros sin default pueden causar reportes vacios |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si no hay PrintBlock, agregar band Detail por defecto | Report sin bands | Insertar PrintBlock con band Detail |
| C2 | Si atributo referenciado no existe en KB, remover del layout | Binding a entidad inexistente | Eliminar la referencia y loguear advertencia |
| C3 | Si formato no coincide con tipo de dato, ajustar formato default por tipo | Fecha con formato numerico | Asignar format(AttributeType) segun tipo base |
| C4 | Si parametro de Query no tiene valor default, asignar Null | Parametro sin default | Agregar `DefaultValue = null` |

## Referencias
- Subagente: `gx-report-expert`
- Implementacion real: `genexuslabs/reporting-controls-library` (Stencil)
- RAG relacionado: `knowledge/skill/genexus-reports.md`
- Constitution: `knowledge/constitution.md`
