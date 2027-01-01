<!-- creado por RAMP -->
# Stencil RAG — GeneXus

## Definición
Un `Stencil` es un objeto para **reutilizar layouts visuales** (partes de pantalla) dentro de Panels, WebPanels y otros Stencils. Se define con la misma estructura que un Panel: Variables, Layout (GXML) y Events.

## Reglas
- **Prohibidas** las secciones `Rules` y `Conditions` en un Stencil.
- Las variables del Stencil (p. ej. `FieldValue`) son su interfaz de datos; los eventos propios se declaran en el Stencil.
- Se usa en un layout con el elemento `<stencil:<Modulo>.<Nombre> name="...">`, y pueden anidarse (un Stencil dentro de otro).
- Las clases usadas deben existir en el Design System asociado.
- Se nombra por módulo (`Component.Common.FieldStencil`).

## No verificado
La forma `Stencil X / Parm in:... / Properties ...` de versiones anteriores no tiene fuente. Cómo se pasan parámetros a un Stencil: confirmar contra un ejemplo real de la KB.

## Fuente
Documentación oficial de GeneXus (objeto Panel; el Stencil se documenta como variante de Panel).

Por MCP no tiene partes de código (ver la skill del Stencil). Sus eventos se editan en el IDE.
