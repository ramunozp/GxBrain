# Image Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-image-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener al menos una variante de imagen | ERROR | Sin variantes no hay contenido visual |
| R2 | Las variantes deben tener formato valido (jpg, png, svg) | ERROR | Formatos no soportados no se renderizan |
| R3 | Debe tener variante por defecto para cada estilo | WARNING | Variante default para cuando no hay especifica |
| R4 | Las variantes deben tener resolucion adecuada | WARNING | Imagenes demasiado grandes afectan performance |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta variante por defecto, sugerir crear una | Image sin default | Crear variante default desde la primera variante disponible |

## Referencias
- Subagente: `gx-image-expert`
- Constitution: `knowledge/constitution.md`
