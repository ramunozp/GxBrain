# DataView Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-dataview-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe definir una fuente de datos externa | ERROR | DataView requiere origen de datos foraneo |
| R2 | Los campos mapeados deben coincidir con la fuente | ERROR | Inconsistencia entre campos declarados y fuente real |
| R3 | Debe tener al menos un campo de resultado | ERROR | Sin campos no tiene proposito funcional |
| R4 | La fuente de datos debe ser accesible desde la KB | WARNING | Verificar conectividad con la fuente externa |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta fuente de datos, sugerir origen por nombre del objeto | DataView sin source | Inferir desde nombre del objeto y tipo de datos |

## Referencias
- Subagente: `gx-dataview-expert`
- Constitution: `knowledge/constitution.md`
