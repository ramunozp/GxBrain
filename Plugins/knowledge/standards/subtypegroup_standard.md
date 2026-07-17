# SubTypeGroup Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-subtypegroup-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener al menos un subtipo definido | ERROR | Sin subtipos no hay especializacion |
| R2 | Los atributos base deben existir en el objeto padre | ERROR | Atributos de subtipo deben existir en la entidad base |
| R3 | Los subtipos deben tener nombres exclusivos | ERROR | No pueden existir subtipos duplicados |
| R4 | Debe haber al menos un atributo discriminante | WARNING | Para identificar que subtipo aplica |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta atributo discriminante, sugerir agregar campo Tipo | SubTypeGroup sin discriminante | Agregar atributo discriminante por defecto |

## Referencias
- Subagente: `gx-subtypegroup-expert`
- Constitution: `knowledge/constitution.md`
