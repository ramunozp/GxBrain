# DSO Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-dso-expert`
> Basado en el runtime real de GeneXus (design-systems, Mercury, Unanimo)
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El DSO debe tener seccion `tokens` con al menos `#colors` y `#spacing` | ERROR | Sin tokens no hay variables para los estilos |
| R2 | Los tokens deben usar tipos fijos de DSO: `#colors`, `#spacing`, `#fonts`, `#fontSizes`, `#borders`, `#radius`, `#shadows`, `#times`, `#mediaQueries`, `#zIndex`, `#opacity` | WARNING | Tipos no reconocidos son ignorados por el IDE |
| R3 | Las variables `$` referenciadas en styles deben existir en tokens | ERROR | Referencia a variable inexistente produce error |
| R4 | Debe declarar `@color-scheme` con al menos una variante (light/dark) | WARNING | Sin variante no hay soporte de modo claro/oscuro |
| R5 | Las regiones (`#region`) no deben estar vacias | WARNING | Region sin contenido no tiene utilidad |
| R6 | No usar valores hardcodeados en styles si existe variable en tokens | WARNING | Preferir `$colors.surface` sobre `#ffffff` |
| R7 | El DSO debe definir `#colors` con las variables base: `surface`, `onSurface`, `primary`, `onPrimary`, `secondary`, `success`, `warning`, `error` | ERROR | Estos son los tokens minimos semanticos |
| R8 | Las variantes de color deben seguir el patron `{color}.{variant}`: `primary.container`, `primary.onContainer` | WARNING | Patron de naming de tokens en design-systems |
| R9 | La paleta de colores debe cumplir WCAG AA (contraste minimo 4.5:1 entre texto y fondo) | WARNING | Bajo contraste afecta accesibilidad |
| R10 | Si el DSO usa `@import` de otro DSO, el DSO importado debe existir en la KB | ERROR | Import a DSO inexistente causa error en el IDE |
| R11 | Web Panels que usan DSO deben tener propiedad `Style` apuntando al DSO | WARNING | Sin Style el DSO no se activa |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta import de DSO base, sugerir `@import` del DSO por defecto de la KB | styles sin @import | Agregar `@import MiDSOBase.MiDSOBase;` |
| C2 | Si una region esta vacia, eliminarla o agregar comentario TODO | Region sin contenido | Eliminar region vacia o agregar `/* TODO: implementar */` |
| C3 | Si un valor hardcodeado tiene variable correspondiente en tokens, reemplazarlo | `#ffffff` cuando existe `$colors.surface` | Reemplazar con variable |
| C4 | Si falta `@color-scheme`, agregar variante light con colores por defecto | tokens sin color-scheme | Agregar `@color-scheme = light { #colors { ... } }` |
| C5 | Si la paleta no sigue la regla 60-30-10, sugerir redistribucion: 60% fondos, 30% textos/bordes, 10% acento/branding | Paleta desbalanceada | Agregar comentario con recomendacion de distribucion 60-30-10 |
| C6 | Si un WebPanel usa DSO pero no tiene Style property, agregarla | WP sin Style | Agregar `Style = "NombreDelDSO"` en Properties |

## Tipos de tokens fijos en DSO

| Tipo | Proposito | Ejemplo |
|------|-----------|---------|
| `#colors` | Colores de fondo, texto, bordes | `brand-primary: #0056b3` |
| `#spacing` | Margenes, padding, gaps | `md: 16px` |
| `#fonts` | Familias tipograficas | `body: 'Segoe UI', sans-serif` |
| `#fontSizes` | Tamanos de texto | `title: 24px` |
| `#borders` | Ancho y estilo de bordes | `default: 1px solid` |
| `#radius` | Esquinas redondeadas | `md: 8px` |
| `#shadows` | Sombras de elevacion | `low: 0 2px 4px rgba(0,0,0,0.08)` |
| `#times` | Duraciones de animacion/transicion | `fast: 120ms` |
| `#mediaQueries` | Breakpoints responsivos | `tablet: 768px` |
| `#zIndex` | Capas de superposicion | `modal: 1000` |
| `#opacity` | Niveles de transparencia | `disabled: 0.5` |

## Clases semanticas estandar (recomendadas para Panels)

`.page`, `.page-header`, `.page-content`, `.page-footer`, `.surface`, `.surface-elevated`, `.surface-muted`, `.text-title`, `.text-subtitle`, `.text-body`, `.text-caption`, `.btn-primary`, `.btn-secondary`, `.btn-ghost`, `.btn-danger`, `.field`, `.field-label`, `.field-help`, `.field-error`, `.state-loading`, `.state-empty`, `.state-error`, `.state-success`

Estas clases se asignan en el layout del Panel via la propiedad `class="..."`. El DSO debe definirlas en `#DesignStyles`.

## Regla 60-30-10 para paletas

- **60%** — Colores dominantes: fondos y superficies (`page-bg`, `surface`, `surface-muted`)
- **30%** — Colores secundarios: textos y bordes (`text-primary`, `text-secondary`, `border`)
- **10%** — Colores de acento: branding y acciones (`brand-primary`, `brand-accent`)

## Referencias
- Subagente: `gx-dso-expert`
- Implementacion real: `genexuslabs/design-systems` (Mercury + Unanimo)
- Wiki: "Design System Object" (GX17 U6+)
- RAG: `knowledge/skill/genexus-webpanel-templates.md`
- Constitution: `knowledge/constitution.md`
