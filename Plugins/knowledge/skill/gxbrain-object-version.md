<!-- skill -->
# Versión Histórica de Objeto — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "qué código tenía la versión 3 de [objeto]"
- "muestra el fuente de la versión 5"
- "cómo estaba el objeto en la versión 2"
- "ver el estado del objeto en esa fecha"
- "versión anterior de [objeto]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/gxbrain-object-version-rag.md`

## Secuencia de herramientas

### Caso: Recuperar versión específica (con versionId conocido)
1. `get_object_version` (objectName, objectType, versionId) → recuperar contenido de esa versión
2. Presentar al usuario: `content`, `author`, `timestamp`, `operation`, `comment`

### Caso: Usuario pide "la versión anterior" sin especificar ID
1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. `get_object_history` (objectName, objectType, max_results: 5) → obtener entradas recientes con versionId
3. Seleccionar la entrada anterior a la más reciente → usar su `entryId` como `versionId`
4. `get_object_version` (objectName, objectType, versionId) → recuperar contenido

### Caso: Usuario pide ver "el código antes de un cambio"
1. `get_object_history` (objectName, objectType) → listar entradas con timestamps
2. Identificar la entrada previa al cambio mencionado
3. `get_object_version` (objectName, objectType, versionId) → recuperar contenido
4. Presentar el `content` y `contentType` al usuario

## Interpretación de content vacío

| Escenario | Acción |
|-----------|--------|
| `note` menciona "Insert" | Objeto fue creado sin código — sugerir ver otra versión |
| `note` menciona "sin ProcedurePart" | Ese tipo de objeto no tiene código fuente |
| `note` null y content vacío | El objeto tenía código vacío en esa versión |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Siempre obtener `versionId` de `get_object_history` antes de llamar `get_object_version` |
| R2 | Presentar `contentType` al usuario (source/events/rules/none) para contextualizar |
| R3 | Si `content` vacío: leer campo `note` y explicar según su valor — nunca inventar |
| R4 | No modificar la KB con datos de versiones históricas sin confirmación explícita |
| R5 | NUNCA decir "la KB no tiene historial de contenido habilitado" — siempre leer el campo `note` |
