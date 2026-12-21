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
2. `create_object` (objectName, objectType=Theme, description) → carpeta: `move_object_to_folder` (targetFolder)
3. `get_object_properties` — revisar propiedades base del Theme creado
4. `update_object_property` — configurar colores, fuentes, breakpoints y clases de controles

### Caso: Modificar propiedad de Theme existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property` — modificar la propiedad específica (color, fuente, breakpoint, clase)

### Caso: Asignar Theme a objeto (WebPanel, Transaction, etc.)
1. `check_object_exists` (Theme)
2. `check_object_exists` (objeto destino)
3. `get_object_properties` (objeto destino)
4. `update_object_property` (propertyName="Theme", propertyValue=<nombre del Theme>) — asignar en el objeto destino

## Nota sobre partes del Theme
El objeto Theme **no tiene EventsPart, RulesPart ni VariablesPart modificables vía MCP**. Toda su configuración (colores, fuentes, clases de controles, breakpoints) se gestiona mediante `get_object_properties` y `update_object_property`.

## Restricciones críticas
- R1: Debe tener clases CSS definidas para controles base (Button, Edit, Grid) — sin ellos los controles aparecen sin formato
- R2: Variables de diseño deben tener valores por defecto — sin fallback el diseño se rompe
- R3: Breakpoints mínimos requeridos: 768px (mobile) y 1024px (tablet) — advertir si faltan
- R4: Contraste de colores debe cumplir WCAG AA (mínimo 4.5:1 entre texto y fondo)
- Nota: Para nuevos proyectos preferir DSO sobre Theme — DSO es el estándar moderno de GeneXus
