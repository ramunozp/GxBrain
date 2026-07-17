# Form Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-form-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Todo control Edit debe tener una variable vinculada | ERROR | Edit sin variable no muestra ni captura datos |
| R2 | Todo Button debe tener un evento asignado | ERROR | Boton sin accion no tiene efecto |
| R3 | Los Grid/Table deben tener Columnas definidas | ERROR | Grid sin columnas no muestra datos |
| R4 | Los controles deben tener etiqueta descriptiva | WARNING | `Edit &var1` sin etiqueta confunde al usuario |
| R5 | El formulario debe estar encapsulado en un Web Form | ERROR | Sin Web Form no hay interfaz visual |
| R6 | ComboBox debe tener lista de opciones o source definido | WARNING | Combo sin opciones no permite seleccion |
| R7 | CheckBox debe tener estado checked o vinculado a booleano | WARNING | CheckBox sin estado no es funcional |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si un Edit no tiene variable vinculada, crear variable VARCHAR(100) | Edit sin variable | Agregar ADD_VARIABLE + vincular al control |
| C2 | Si un Button no tiene evento, crear evento con nombre del boton | Boton sin evento | Crear `Event <BotonNombre>\n  // TODO\nEndEvent` |
| C3 | Si un ComboBox no tiene opciones, asignar Values por defecto | Combo sin source | Agregar `Values: Opcion1, Opcion2, Opcion3` |

## Referencias
- Subagente: `gx-form-expert`
- RAG relacionado: `knowledge/rag/genexus-form-rag.md`
- Chameleon: ch-edit, ch-combo-box, ch-checkbox, ch-radio-group, ch-switch, ch-slider, ch-rating
- Constitution: `knowledge/constitution.md`
