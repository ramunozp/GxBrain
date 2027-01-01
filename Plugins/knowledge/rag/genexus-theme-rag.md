<!-- creado por RAMP -->
# Theme RAG — GeneXus

## Definición
El **Theme** define la apariencia visual de la aplicación (clases de estilo aplicadas a controles). En el flujo moderno de GeneXus 18 el estilo se concentra en el **Design System Object (DSO)**: *tokens* (colores, tipografías, espaciados) y *styles* (clases CSS-like) enlazados por la propiedad `Style` del objeto.

## Qué hacer
- Para estilos de objetos nuevos, usar el DSO: ver `genexus-dso-rag.md`.
- Las clases usadas en un layout deben existir en el Design System asociado a ese objeto.
- Herramientas de tema: `add_theme_color`, `add_theme_style`.

## No verificado
La sintaxis textual de un `Theme` (propiedades, breakpoints, formato de colores) no se documenta porque no se encontró fuente; la forma `Theme MiTema / Color PrimaryColor = ...` de versiones anteriores era inventada. Antes de editar, leer el objeto con `get_object_properties` (`describe_design` / `get_design_class` describen diseños de GxBrain, no objetos Theme).

## Fuente
Documentación oficial de GeneXus (Design System y Theme).
