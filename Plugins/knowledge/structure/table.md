# Table — Partes y propiedades modificables

## ¿Qué es una Table?

Representación física de una Transaction en la base de datos. GeneXus la genera automáticamente a partir de la estructura de la Transaction.

## Partes del objeto

| Part | Contenido | Lectura | Escritura |
|------|-----------|---------|-----------|
| TablePart | Estructura de columnas (atributo, tipo, longitud, PK, FK, nullable) | `get_part_content(name, "TablePart")` | Lectura/escritura (via Source property) |
| IndexPart | Índices definidos en la tabla (nombre, columnas, unique) | `get_part_content(name, "IndexPart")` | `table_manage_index` |

## Propiedades modificables

| Propiedad | Descripción | Tool MCP |
|-----------|-------------|----------|
| Name | Nombre de la tabla | `set_property(name, "Name", nuevoNombre)` |
| Description | Descripción | `set_property(name, "Description", texto)` |

## Restricciones

- Las tablas **no se crean manualmente** — son generadas por Transactions
- La Primary Key se define en la Transaction, no en la Table
- FK deben tener índice asociado para performance
- Índices con prefijo `idx_<tabla>_<campo>`
- Sincronizar Table con Transaction origen

## Índices

Los índices se pueden agregar o eliminar de la tabla mediante `table_manage_index`:

```json
{
  "action": "add",
  "tableName": "Producto",
  "indexName": "idx_producto_nombre",
  "columns": "ProductoNombre",
  "unique": false
}
```

Campos más selectivos primero en índices compuestos.
