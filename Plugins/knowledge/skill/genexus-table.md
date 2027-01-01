<!-- skill -->
# Table — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "consulta la estructura de la tabla..."
- "revisa los índices de la tabla..."
- "agrega índice a la tabla..."
- "sincroniza la tabla con la transaction..."
- "la tabla no tiene índice en la FK..."
- "verifica la PK de..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-table-rag.md`

## Secuencia de herramientas

### Caso: Consultar estructura de tabla
1. `check_object_exists` (objectName: nombre de la Transaction origen, objectType: "Transaction")
2. `get_transaction_attributes` (objectName, objectType: "Transaction") → leer atributos y PK de la Transaction
3. `get_object_properties` (objectName: nombre de la tabla física) → verificar estado actual

### Caso: Agregar índice a tabla
1. `check_object_exists` (objectName: Transaction origen, objectType: "Transaction")
2. `get_transaction_attributes` → confirmar que los campos del índice existen
3. `table_manage_index` (objectName, objectType: "Transaction", action: "create", indexName: "U<tabla><campo>", columns: "campo1,campo2", [isUnique])

### Caso: Verificar/corregir índices de FK
1. `check_object_exists` (objectName: Transaction origen, objectType: "Transaction")
2. `get_transaction_attributes` → identificar campos FK (campos que referencian PK de otra Transaction)
3. Para cada FK sin índice: `table_manage_index` (objectName, objectType: "Transaction", action: "create", indexName: "U<tabla><fkCampo>", columns: "fkCampo")

### Caso: Eliminar índice de tabla
1. `check_object_exists` (objectName: Transaction origen, objectType: "Transaction")
2. `table_manage_index` (objectName, objectType: "Transaction", action: "drop", indexName). Para ver antes los índices: `action: "list"`

## Restricciones críticas
- La PK se define en la Transaction, no directamente en la Table — para corregir PK faltante, actuar sobre la Transaction (R1/C1)
- La Table se sincroniza automáticamente con su Transaction — no manipular columnas directamente
- Índices de usuario con prefijo `U`; los `I` son automáticos y no se tocan (R2)
- Toda FK debe tener índice asociado — sin él los joins degradan performance (R3/C2)
- Índices compuestos: campo más selectivo primero (R5)
- La Table y su Transaction origen deben estar alineadas — cambios estructurales se hacen en la Transaction (R4)
