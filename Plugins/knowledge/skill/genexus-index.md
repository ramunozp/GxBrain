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
2. `get_transaction_attributes` (objectName, objectType: "Transaction") → verificar que los campos del índice existen en la Transaction
3. `table_manage_index` (objectName, objectType: "Transaction", action: "create", indexName: "U<tabla><campo>", columns: "campo1,campo2" — atributos separados por coma; opcional isUnique, levelIndex)

### Caso: Crear índice compuesto
1. `check_object_exists` (objectName, objectType: "Transaction")
2. `get_transaction_attributes` → verificar todos los campos que formarán el índice
3. `table_manage_index` (objectName, objectType: "Transaction", action: "create", indexName: "U<tabla><campo1><campo2>", columns: "campo_mas_selectivo_primero,campo2")

### Caso: Eliminar índice
1. `check_object_exists` (objectName, objectType: "Transaction")
2. `table_manage_index` (objectName, objectType: "Transaction", action: "drop", indexName) — para ver los índices de la tabla usar action: "list"; los automáticos (`source: Automatic`) no se pueden borrar

## Restricciones críticas
- Los índices de usuario llevan prefijo `U` (los `I` son automáticos y no se crean ni modifican) — ej. `UClienteEmail` (R1; fuente Nexa `object-table.md`)
- FK deben tener índice — sin él los joins degradan performance (R2)
- En índices compuestos, el campo más selectivo va primero (R4)
- No crear índices redundantes sobre el mismo campo (R5)
- No indexar campos con baja cardinalidad (Boolean, estados con 2-3 valores)
- Los índices se definen en el contexto de la Transaction, no directamente en la Table
