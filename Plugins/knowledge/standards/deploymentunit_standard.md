# DeploymentUnit Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-deploymentunit-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener al menos un objeto asignado | ERROR | Unidad sin objetos no despliega nada |
| R2 | Los objetos asignados deben existir en la KB | ERROR | Objeto referenciado debe existir |
| R3 | La categoria de deployment debe estar definida | WARNING | frontend, backend, services, etc. |
| R4 | Los objetos no deben estar en multiples DeploymentUnits | WARNING | Un objeto solo puede pertenecer a una DPU |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta categoria, asignar backend por defecto | DPU sin categoria | Asignar `Category = "backend"` |

## Referencias
- Subagente: `gx-deploymentunit-expert`
- Constitution: `knowledge/constitution.md`
