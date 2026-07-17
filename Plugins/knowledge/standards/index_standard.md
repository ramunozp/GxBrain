# Index Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-index-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Los indices deben nombrarse con prefijo `idx_` | WARNING | `idx_cliente_email`, no `indice1` |
| R2 | Los campos de Foreign Key deben tener indice | WARNING | FK sin indice degrada performance en joins |
| R3 | Campos frecuentemente buscados deben tener indice | WARNING | Nombres, emails, fechas de busqueda frecuente |
| R4 | Indices compuestos deben tener el campo mas selectivo primero | WARNING | Selectividad determina eficiencia del indice |
| R5 | No crear indices redundantes (mismo campo en varios indices) | WARNING | Indices duplicados consumen espacio sin beneficio |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si un campo FK no tiene indice, agregar `idx_<tabla>_<campo>` | FK sin indice | Crear indice con nombre estandar |
| C2 | Si el indice no tiene prefijo `idx_`, renombrarlo | Indice sin prefijo | Agregar prefijo `idx_` al nombre |

## Referencias
- Subagente: `gx-index-expert`
- RAG relacionado: `knowledge/rag/genexus-transactions-rag.md`
- Constitution: `knowledge/constitution.md`
