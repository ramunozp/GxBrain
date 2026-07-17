# Domain Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-domain-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El dominio debe tener formato `Id:Desc` en sus valores enumerados | ERROR | Cada valor debe seguir el patron `Codigo:Descripcion` (ej: `V:Valido`, `I:Invalido`) |
| R2 | El tipo base debe ser compatible con los valores definidos | ERROR | VARCHAR para textos, Numeric para numeros, Date para fechas |
| R3 | No pueden existir valores duplicados en la coleccion | ERROR | Cada `Id` debe ser unico dentro del dominio |
| R4 | La longitud del tipo base debe ser coherente con el maximo valor | WARNING | Si un valor tiene 50 caracteres, el tipo debe soportarlo |
| R5 | La descripcion debe ser descriptiva del proposito del dominio | WARNING | Evitar descripciones genericas como "Dominio de prueba" |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si un valor no tiene formato `Id:Desc`, corregirlo automaticamente | Valor sin `:` | Dividir por el primer espacio y usar como separador `:` |
| C2 | Si hay valores duplicados, eliminar los redundantes manteniendo el primero | Mismo `Id` en 2+ valores | Conservar solo la primera ocurrencia, loguear la eliminacion |
| C3 | Inferir tipo base por semantica del nombre | Nombre del dominio sugiere tipo | Si contiene "Precio", "Monto" o "Total" → forzar `Numeric(12.2)`. Si contiene "Fecha" → `Date`. Si contiene "Email" → `VARCHAR(100)` |

## Referencias
- Subagente: `gx-domain-expert`
- RAG relacionado: `knowledge/rag/genexus-sintaxis-rag.md`
- Constitution: `knowledge/constitution.md`
