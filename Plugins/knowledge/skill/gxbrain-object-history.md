<!-- skill -->
# Historial de Objetos GeneXus — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "muéstrame el historial de [objeto]"
- "quién modificó [objeto]"
- "cuándo se cambió [objeto]"
- "historial de cambios de [objeto]"
- "qué cambios tuvo [objeto]"
- "cuándo fue la última modificación de [objeto]"
- "show history of [object]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/gxbrain-object-history-rag.md`

## Secuencia de herramientas

### Caso: Consultar historial de un objeto conocido
1. `check_object_exists` (objectName, objectType) → confirmar que el objeto existe en la KB
2. `get_object_history` (objectName, objectType, max_results: 20) → obtener historial
3. Presentar al usuario: timestamp, operation (Insert/Update/Delete), userId por entrada

### Caso: Usuario no especifica el tipo del objeto
1. `get_object_context` (objectName) → determinar tipo del objeto
2. `get_object_history` (objectName, objectType: detectado) → obtener historial

## Interpretación del resultado

| Valor operation | Significado |
|-----------------|-------------|
| `Insert` | Objeto fue creado en esa versión |
| `Update` | Objeto fue modificado |
| `Delete` | Objeto fue eliminado |

Si `historyCount` es 0: informar al usuario que no se encontraron cambios registrados.

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Nunca confundir historial de KB (cambios de objeto) con historial de sesión (chat) |
| R2 | Si el usuario pregunta por "historial de conversación": usar `get_recent_history`, no esta tool |
| R3 | Si historyCount=0: informar, no inventar entradas |
| R4 | Para `get_object_version` usa el campo `versionId` de la entrada. `entryId` es el identificador de la entrada del historial y no sirve para esa tool |
