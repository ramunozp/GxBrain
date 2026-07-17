# Rewriter Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-rewriter-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Rewriter debe tener al menos una regla de reescritura definida | ERROR | Sin reglas no tiene proposito |
| R2 | El patron de busqueda debe ser una expresion regular valida | ERROR | Regex mal formada causa errores en tiempo de ejecucion |
| R3 | El reemplazo debe especificar el resultado esperado | WARNING | Debe quedar claro que produce la reescritura |
| R4 | Las reglas deben probarse antes de desplegarse | INFO | Recomendar uso de sandbox de pruebas |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si una regex no compila, sugerir corregir escapado de caracteres | Regex invalida | Escapar caracteres especiales automaticamente |

## Referencias
- Subagente: `gx-rewriter-expert`
- Constitution: `knowledge/constitution.md`
