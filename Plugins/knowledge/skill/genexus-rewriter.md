<!-- skill -->
# Rewriter — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un Rewriter / objeto de reescritura de URLs
- Mapear una URL amigable a un objeto web (ejemplo: `clientes/{&Id}` → `ClienteDetalle`)

Rewriter es alias de URLRewrite: usa el caso de URLRewrite (`genexus-urlrewrite`).

## RAG de referencia
`knowledge/rag/genexus-rewriter-rag.md`

## Secuencia de herramientas

### Caso: Crear nuevo Rewriter con reglas
Usa `check_object_exists` y `create_object` con `objectType: URLRewrite` (no existe `create_object` para Rewriter), y luego `add_urlrewrite_rule` por cada regla (`friendlyName`, `targetObject`). Detalle en `genexus-urlrewrite`.

### Caso: Agregar regla a Rewriter existente
1. `check_object_exists` (objectType="URLRewrite")
2. Ninguna tool lee las reglas actuales: pide al usuario que las copie
3. `add_urlrewrite_rule` → agregar la regla

### Caso: Leer reglas de un Rewriter
1. Ninguna tool lee las reglas de un URLRewrite: pide al usuario que las copie desde el IDE de GeneXus

## Restricciones críticas
- Dos reglas que matchean la misma URL generan comportamiento indeterminado
- Las reglas más específicas deben definirse antes que las genéricas
- No se usan expresiones regulares en las reglas: el formato es `<fuente> => <destino>;`
