# Document Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-document-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener una plantilla de documento definida | ERROR | Sin plantilla no hay documento a generar |
| R2 | La plantilla debe usar formato compatible (docx, pdf, html) | ERROR | Formato no soportado no puede generarse |
| R3 | Los campos variables deben estar definidos en la plantilla | WARNING | Campos sin definicion no se reemplazan |
| R4 | El documento debe tener un nombre de salida definido | WARNING | Sin nombre el archivo generado no es identificable |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta formato de salida, asumir PDF por defecto | Document sin formato | Asignar `OutputFormat = "PDF"` |

## Referencias
- Subagente: `gx-document-expert`
- Constitution: `knowledge/constitution.md`
