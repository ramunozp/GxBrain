# Language Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-language-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener al menos un mensaje de texto definido | ERROR | Sin traducciones no tiene proposito |
| R2 | Las claves de traduccion deben ser unicas | ERROR | No pueden existir claves duplicadas |
| R3 | Las traducciones deben estar completas para cada idioma | WARNING | Claves sin traduccion generan texto faltante |
| R4 | Debe usar el codigo de idioma ISO correspondiente | WARNING | Usar es-ES, en-US, pt-BR, etc. |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si una clave no tiene traduccion en un idioma, copiar del idioma default | Traduccion faltante | Usar valor del idioma base como fallback |

## Referencias
- Subagente: `gx-language-expert`
- Constitution: `knowledge/constitution.md`
