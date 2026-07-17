<!-- skill -->
# Index — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega un índice a..."
- "crea índice sobre el campo..."
- "optimiza las búsquedas de..."
- "índice compuesto para..."
- "elimina el índice..."
- "la FK necesita índice"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-index-rag.md`

## Secuencia de herramientas

### Caso: Crear índice en Transaction
1. `check_object_exists` (objectName: nombre de la Transaction, objectType: "Transaction") → confirmar que la Transaction existe
2. `get_transaction_attributes` (transactionName) → verificar que los campos del índice existen en la Transaction
3. `table_manage_index` (transactionName, action: "create", indexName: "idx_<tabla>_<campo>", fields: [...])

### Caso: Crear índice compuesto
1. `check_object_exists` (objectName, objectType: "Transaction")
2. `get_transaction_attributes` → verificar todos los campos que formarán el índice
3. `table_manage_index` (transactionName, action: "create", indexName: "idx_<tabla>_<campo1>_<campo2>", fields: [campo_mas_selectivo_primero, ...])

### Caso: Eliminar índice
1. `check_object_exists` (objectName, objectType: "Transaction")
2. `table_manage_index` (transactionName, action: "delete", indexName)

## Validación obligatoria
Aplicar `knowledge/standards/index_standard.md` antes de confirmar la operación.

## Restricciones críticas
- Nombre siempre con prefijo `idx_` — ej. `idx_cliente_email` (R1)
- FK deben tener índice — sin él los joins degradan performance (R2)
- En índices compuestos, el campo más selectivo va primero (R4)
- No crear índices redundantes sobre el mismo campo (R5)
- No indexar campos con baja cardinalidad (Boolean, estados con 2-3 valores)
- Los índices se definen en el contexto de la Transaction, no directamente en la Table
