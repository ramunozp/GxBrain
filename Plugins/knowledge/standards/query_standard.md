# Query Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-query-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La Query debe tener una sentencia SELECT o For Each | ERROR | Sin consulta no es una Query valida |
| R2 | Debe tener una clausula WHERE definida | WARNING | Queries sin filtro pueden ser costosas |
| R3 | Los campos del SELECT deben tener alias descriptivos | WARNING | Evitar campos sin nombre en resultados |
| R4 | Las tablas deben existir en la KB | ERROR | No se puede consultar sobre tablas inexistentes |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta WHERE, agregar comentario de advertencia de performance | Query sin filtro | Agregar `// Performance: considere agregar filtro WHERE` |
| C2 | Si un campo no tiene alias, generarlo desde el nombre del campo | Campo sin alias | Asignar alias igual al nombre del campo |

## Referencias
- Subagente: `gx-query-expert`
- Constitution: `knowledge/constitution.md`
