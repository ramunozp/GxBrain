# UserControl Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-usercontrol-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El archivo `.control` debe existir con la definicion del control | ERROR | Sin archivo .control no es un UserControl valido |
| R2 | Las propiedades expuestas deben tener nombre descriptivo y tipo | ERROR | Propiedades como `Prop1` no son aceptables |
| R3 | La definicion del .control debe contener tipos explicitos | ERROR | Cada propiedad debe tener tipo definido en la metadata |
| R4 | Los scripts JS asociados deben ser standalone (sin dependencias externas) | WARNING | Evitar dependencias que no esten empaquetadas con la KB |
| R5 | Los scripts JS deben estar correctamente referenciados desde el .control | WARNING | La ruta al script debe ser valida dentro de la estructura de la KB |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si una propiedad se llama `Prop1`, `Prop2`, etc., renombrar semanticamente | `Prop1` sin significado | Inferir nombre por el tipo de dato: `ValorMinimo`, `ColorFondo`, etc. |
| C2 | Si un script JS tiene dependencia externa sin declarar, loguear advertencia | `require()` o `import` sin declaracion | Agregar comentario en el .control: `// Dependencia: [nombre]` |

## Referencias
- Subagente: `gx-usercontrol-expert`
- RAG relacionado: Proximamente
- Constitution: `knowledge/constitution.md`
