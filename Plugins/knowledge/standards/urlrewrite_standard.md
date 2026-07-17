# URLRewrite Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-urlrewrite-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener un patron de URL definido | ERROR | Sin patron no hay reescritura |
| R2 | El destino debe ser un objeto valido de la KB | ERROR | La URL debe redirigir a un objeto existente |
| R3 | Los parametros de la URL deben estar documentados | WARNING | Parametros sin documentacion son dificiles de usar |
| R4 | No debe haber reglas conflictivas entre si | WARNING | Dos reglas no deben matchear la misma URL |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si el destino no existe, marcar como roto | URLRewrite con destino invalido | Warning y sugerir objeto valido |

## Referencias
- Subagente: `gx-urlrewrite-expert`
- Constitution: `knowledge/constitution.md`
