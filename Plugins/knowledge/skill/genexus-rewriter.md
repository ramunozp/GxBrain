<!-- skill -->
# Rewriter — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un Rewriter / objeto de reescritura de URLs
- Definir reglas de transformación de URL con regex
- Crear redirecciones con expresiones regulares
- URLs amigables con captura de parámetros dinámicos
- Configurar reglas de reescritura avanzadas (no simples mapeos)

## RAG de referencia
`knowledge/rag/genexus-rewriter-rag.md`

## Secuencia de herramientas

### Caso: Crear nuevo Rewriter con reglas
1. `check_object_exists` (objectName, objectType: Rewriter) — verificar que no exista Rewriter con ese nombre
2. `create_object` — `objectName: <Nombre>`, `objectType: Rewriter`, `description`; si debe ir en una carpeta: `move_object_to_folder` (`targetFolder`)
3. `set_part_content` — `objectName`, `objectType`, `partName`, `content` con el bloque de reglas (patrón y reemplazo de cada regla). Nota: `Rewriter` no figura en `KbObjectPartRegistry`; el tipo registrado más cercano es `URLRewrite` (solo `RulesPart`). Verificar con `get_available_parts` (objectType) el `partName` válido antes de escribir

### Caso: Agregar regla a Rewriter existente
1. `check_object_exists` — verificar que el Rewriter existe
2. `get_available_parts` (objectType) → ver qué part tiene el tipo; leer las reglas actuales con `get_part_content` (objectName, objectType, partName) para detectar conflictos
3. `set_part_content` (objectName, objectType, partName, content) — agregar nueva regla al bloque existente (sobrescribe el part: incluir las reglas leídas)

### Caso: Leer reglas de un Rewriter
1. `get_part_content` (objectName, objectType, partName) — obtener todas las reglas definidas (partName según `get_available_parts`)

## Restricciones críticas
- Regex mal formada causa error en runtime — validar antes de guardar
- Dos reglas que matchean la misma URL generan comportamiento indeterminado
- Las reglas más específicas deben definirse antes que las genéricas
- Diferencia con URLRewrite: Rewriter usa regex compleja; URLRewrite usa mapeo simple path→objeto
