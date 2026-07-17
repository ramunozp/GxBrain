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

## Validación obligatoria
`knowledge/standards/rewriter_standard.md`

Antes de guardar, verificar:
- **R1 (ERROR)**: al menos una regla de reescritura definida
- **R2 (ERROR)**: el patrón de cada regla es una regex válida — si falla, escapar caracteres (C1)
- **R3 (WARNING)**: cada regla documenta el resultado esperado del reemplazo
- **R4 (INFO)**: recomendar probar reglas en entorno de desarrollo antes de desplegar

## Restricciones críticas
- Regex mal formada causa error en runtime — validar antes de guardar
- Dos reglas que matchean la misma URL generan comportamiento indeterminado
- Las reglas más específicas deben definirse antes que las genéricas
- Diferencia con URLRewrite: Rewriter usa regex compleja; URLRewrite usa mapeo simple path→objeto
