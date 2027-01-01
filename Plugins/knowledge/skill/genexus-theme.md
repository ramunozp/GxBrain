<!-- skill -->
# Theme — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un Theme", "nuevo tema visual"
- "modifica el Theme X", "cambia colores del tema"
- "configura breakpoints del tema", "agregar clase CSS al Theme"
- "asignar Theme a objeto", "el Theme no se aplica"

## RAG de referencia
`knowledge/rag/genexus-theme-rag.md`

## Secuencia de herramientas

### Caso: Crear Theme nuevo
1. `check_object_exists` — verificar que no exista
2. `create_object` (objectName, objectType=Theme, description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `get_object_properties` — revisar propiedades base del Theme creado
4. `add_theme_color` (objectName, colorName, colorHex) — agregar cada color de la paleta
5. `add_theme_style` (objectName, css) — agregar clases CSS de estilo

### Caso: Modificar Theme existente
1. `check_object_exists`
2. `get_object_properties`
3. Colores: `add_theme_color` (objectName, colorName, colorHex). Estilos: `add_theme_style` (objectName, css).

### Caso: Asignar Theme a objeto (WebPanel, Transaction, etc.)
1. `check_object_exists` del Theme
2. `check_object_exists` del objeto destino
3. `get_object_properties` (objeto destino)
4. `update_object_property` (propertyName="Theme", propertyValue=<nombre del Theme>) — asignar en el objeto destino

## Nota sobre partes del Theme
El objeto Theme **no tiene EventsPart, RulesPart ni VariablesPart modificables vía MCP**. Los colores se agregan con `add_theme_color` y las clases con `add_theme_style`; las propiedades del objeto se leen y cambian con `get_object_properties` y `update_object_property`.

## Restricciones críticas
- R1: Para estilos de objetos nuevos usa DSO (ver `genexus-dso`); el Theme se mantiene por compatibilidad
- R2: Las clases que usa un layout deben existir en el Theme o DSO asignado; `get_design_class` y `describe_design` las muestran
- Nota: Para nuevos proyectos preferir DSO sobre Theme — DSO es el estándar moderno de GeneXus
- No verificado: breakpoints recomendados y umbrales de contraste para Theme; no los impongas sin confirmarlos.
