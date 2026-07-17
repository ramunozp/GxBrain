# Module Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-module-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Todo objeto debe tener modulo asignado | WARNING | Objetos sin modulo quedan en raiz de la KB |
| R2 | El modulo debe existir antes de asignar el objeto | ERROR | No referenciar modulos que no existen |
| R3 | Las carpetas deben tener nombres jerarquicos descriptivos | WARNING | `Calculos/IVA` no `Carpeta1/Carpeta2` |
| R4 | La profundidad maxima de carpetas es 3 niveles | WARNING | Mas de 3 niveles complica la navegacion |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si el modulo no existe, crearlo automaticamente | Modulo inexistente | Agregar CREATE_MODULE antes de CREATE_OBJECT |
| C2 | Si la carpeta no existe, crearla bajo el modulo especificado | Carpeta inexistente | Agregar CREATE_FOLDER con el modulo como padre |

## Referencias
- Subagente: `gx-module-expert`
- RAG relacionado: `knowledge/skill/genexus-modules-folders.md`
- Constitution: `knowledge/constitution.md`
