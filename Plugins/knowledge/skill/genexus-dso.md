<!-- skill -->
# DSO (Design System Object) — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un DSO", "nuevo Design System", "nuevo DesignSystem"
- "agrega tokens al DSO", "modifica estilos del DSO"
- "configura dark mode", "agrega color-scheme al DSO"
- "el Panel/WebPanel no tiene estilos aplicados", "asignar DSO a Panel"
- "modifica el DSO X"

## RAG de referencia
`knowledge/rag/genexus-dso-rag.md`

## Secuencia de herramientas

### Caso: Crear DSO nuevo
1. `check_object_exists` — verificar que no exista
2. `create_object` (objectName, objectType=DesignSystem, description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `get_object_properties` (objectName, objectType) — revisar propiedades del DSO creado
4. `update_object_property` (objectName, propertyName, propertyValue) — agregar/modificar tokens (`#colors`, `#spacing`, etc.) y estilos

### Caso: Modificar tokens o estilos de DSO existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property` (objectName, propertyName, propertyValue) — modificar la propiedad correspondiente (tokens, styles, description)

### Caso: Asignar DSO a Panel o WebPanel
1. `check_object_exists` (DSO)
2. `check_object_exists` (Panel/WebPanel destino)
3. `get_object_properties` (Panel/WebPanel)
4. `update_object_property` (objectName: Panel/WebPanel, propertyName: "Style", propertyValue: nombre del DSO) — asignar propiedad `Style`

## Restricciones críticas
- R1: Debe tener sección `tokens` con al menos `#colors` y `#spacing`
- R3: Variables `$` en styles deben estar declaradas en tokens — nunca referenciar variable no definida
- R4: Declarar `@color-scheme` con al menos variante `light`
- R6: No usar valores hardcodeados en styles si existe variable en tokens (`$colors.surface` no `#ffffff`)
- R7: `#colors` debe incluir tokens semánticos base: `surface`, `onSurface`, `primary`, `onPrimary`, `secondary`, `success`, `warning`, `error`
- R10: Si usa `@import`, el DSO importado debe existir en la KB — verificar con `check_object_exists`
- R11: Panels/WebPanels que usen el DSO deben tener propiedad `Style` apuntando a él
