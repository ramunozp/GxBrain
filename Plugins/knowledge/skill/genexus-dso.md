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
`create_object` no crea DSO. Se crea con `create_design`:
1. `check_object_exists` — verificar que no exista
2. `create_design` (name, tokensJson, source, baseLibrary) — `tokensJson` admite: `primary`, `secondary`, `accent`, `success`, `warning`, `danger`, `info`, `neutrals` (lista), `fontFamily`, `radius`, `shadow`, `spacingBase`. `baseLibrary` por defecto es `GeneXusUnanimo.UnanimoWeb`. Solo existe en GeneXus 18.
3. `dump_dso` (name) — revisar tokens y estilos generados

### Caso: Modificar tokens o estilos de DSO existente
1. `check_object_exists`
2. `dump_dso` (name) — leer tokens y estilos actuales
3. No hay una tool verificada que edite tokens o estilos de un DSO existente. Explícalo al usuario y no uses `update_object_property` para tokens sin confirmarlo antes.

### Caso: Asignar DSO a Panel o WebPanel
1. `check_object_exists` del DSO
2. `check_object_exists` del Panel/WebPanel destino
3. `get_object_properties` (Panel/WebPanel)
4. `update_object_property` (objectName: Panel/WebPanel, propertyName: "Style", propertyValue: nombre del DSO) — asignar propiedad `Style`

## Restricciones críticas
- R1: Debe tener sección `tokens` con `#colors` (la genera `create_design`; `#fonts` se agrega si hay `fontFamily`)
- R3: Variables `$` en styles deben estar declaradas en tokens — nunca referenciar variable no definida
- R4: Declarar `@color-scheme` con al menos variante `light`
- R6: No usar valores hardcodeados en styles si existe variable en tokens (`$colors.surface` no `#ffffff`)
- R7: `#colors` usa nombres en kebab-case, como los genera `create_design`: `primary`, `on-primary`, `secondary`, `on-secondary`, `surface`, `background`
- R10: Si usa `@import`, el DSO importado debe existir en la KB — verificar con `check_object_exists`
- R11: Panels/WebPanels que usen el DSO deben tener propiedad `Style` apuntando a él
