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
1. `check_object_exists` — verificar que no exista Rewriter con ese nombre
2. `create_object` — `type: Rewriter`, `name: <Nombre>`, `folder: <carpeta>`
3. `set_part_content` — escribir el bloque de reglas con patrón y reemplazo para cada regla

### Caso: Agregar regla a Rewriter existente
1. `check_object_exists` — verificar que el Rewriter existe
2. `get_source_part` — leer reglas actuales para detectar conflictos
3. `set_part_content` — agregar nueva regla al bloque existente

### Caso: Leer reglas de un Rewriter
1. `get_source_part` — obtener todas las reglas definidas

## Restricciones críticas
- Regex mal formada causa error en runtime — validar antes de guardar
- Dos reglas que matchean la misma URL generan comportamiento indeterminado
- Las reglas más específicas deben definirse antes que las genéricas
- Diferencia con URLRewrite: Rewriter usa regex compleja; URLRewrite usa mapeo simple path→objeto
