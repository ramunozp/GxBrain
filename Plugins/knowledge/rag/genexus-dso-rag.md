<!-- creado por RAMP -->
# DSO RAG — GeneXus (Design System Object)

## Definición
Objeto que define estilos visuales mediante tokens y CSS. Reemplaza los Themes tradicionales.

## Estructura: tokens

```css
tokens App (color-scheme:dark|[light]) {
    @color-scheme = light {
        #colors { surface: #ffffff; primary: #1A73E8; }
        #opacity { mask-opacity: $opacity.s; }
    }
    #spacing { inset-m: 16px; stack-l: 16px; }
}
```

## Estructura: styles

```css
styles App {
    @import GeneXusUnanimo.UnanimoWeb;
    #region Buttons
        .Button.Primary {
            background-color: $colors.primary;
            color: $colors.on-primary;
        }
    #endregion
}
```

## Creación con tools
`create_design` crea el DSO a partir de `tokensJson` (colores de marca, fuente, radio, sombra, espaciado base) e importa la base `GeneXusUnanimo.UnanimoWeb` por defecto. Genera `#colors` (nombres en kebab-case, p. ej. `on-primary`) y `#fonts` si hay `fontFamily`. Solo en GeneXus 18. `dump_dso` muestra lo generado.

## Variables disponibles
`$colors.*`, `$fonts.*`, `$fontSizes.*`, `$spacing.*`, `$opacity.*`, `$radius.*`, `$shadows.*`, `$borders.*`

## Reglas TDD clave
- Import de GeneXusUnanimo presente
- Variables $ referenciadas existen en tokens
- `@color-scheme` declarado con variantes
- Regiones no vacías
- Sin valores hardcodeados en styles
