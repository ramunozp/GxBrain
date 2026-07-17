# DataSelector Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-dataselector-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El DataSelector debe tener al menos una condicion Where | ERROR | Sin filtro no tiene sentido como selector |
| R2 | Debe tener clausula Order definida para listados | WARNING | Sin orden, el resultado puede ser impredecible |
| R3 | Los parametros externos deben estar tipados | WARNING | Variables referenciadas deben existir en el contexto |
| R4 | No debe contener logica de negocios | ERROR | DataSelector es solo filtros, no Rules ni Source |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si no hay Order, agregar Order por el primer atributo del Where | DataSelector sin Order | Agregar `Order [primer campo del Where]` |
| C2 | Si el nombre no comienza con verbo, sugerir prefijo descriptivo | Nombre generico | Marcar warning de naming |

## Referencias
- Subagente: `gx-dataselector-expert`
- RAG relacionado: `knowledge/skill/genexus-dataselector.md`
- Constitution: `knowledge/constitution.md`
