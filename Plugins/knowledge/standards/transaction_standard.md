# Transaction Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-transaction-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La Transaction debe tener al menos una PK marcada con `*` | ERROR | Siempre debe existir `*Id` o similar como llave primaria |
| R2 | La PK debe tener prefijo `*Id` o `*Codigo` convencional | WARNING | Usar `*Id` como PK (ej: `ClienteId *`) |
| R3 | Debe existir al menos un atributo de descripcion legible | WARNING | Nombre, Descripcion o similar para identificar el registro |
| R4 | Las Foreign Keys deben referenciar tablas existentes | ERROR | FK debe tener `Reference TablaExterna.Id` |
| R5 | Los niveles anidados deben tener relacion 1:N con el nivel padre | ERROR | Un nivel hijo debe referenciar la PK del nivel padre |
| R6 | Los indices deben nombrarse con prefijo `idx_` | WARNING | Convencion de naming: `idx_nombre_descriptivo` |
| R7 | No deben existir niveles sin atributos | WARNING | Un nivel vacio no tiene sentido estructural |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si no hay PK, crear `*Id` como Numeric(10) autoincremental | Tabla sin `*` | Agregar `Id *` como primer atributo del nivel raiz |
| C2 | Si un atributo termina en `Id` y no tiene Reference, sugerir FK | `ClienteId` sin FK | Agregar `Reference ClienteId Cliente.Id` si la tabla Cliente existe |
| C3 | Si no hay atributo de descripcion, agregar `Nombre` como VARCHAR(100) | TRN sin descripcion | Agregar `Nombre` como atributo descriptivo |

## Referencias
- Subagente: `gx-transaction-expert`
- RAG relacionado: `knowledge/rag/genexus-transactions-rag.md`
- Constitution: `knowledge/constitution.md`
