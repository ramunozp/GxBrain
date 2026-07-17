# Table Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-table-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La Table debe tener al menos una Primary Key | ERROR | Toda tabla requiere PK para integridad |
| R2 | Los indices deben tener prefijo `idx_` | WARNING | Convencion de naming estandar |
| R3 | FK deben tener indice asociado | WARNING | Indices en FK mejoran performance de joins |
| R4 | La tabla debe sincronizarse con su Transaction origen | ERROR | Table y Transaction deben estar alineadas |
| R5 | Indices compuestos deben tener campo mas selectivo primero | WARNING | Optimizacion de queries |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta PK, notificar que debe definirse en la Transaction origen | Table sin PK | La PK se define en Transaction, no en Table |
| C2 | Si FK no tiene indice, sugerir crearlo | FK sin indice | Agregar `idx_<tabla>_<campo>` |

## Referencias
- Subagente: `gx-table-expert`
- RAG relacionado: `nexa/references/object-table.md`
- Constitution: `knowledge/constitution.md`
