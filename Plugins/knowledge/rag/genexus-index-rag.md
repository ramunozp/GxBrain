<!-- creado por RAMP -->
# Index RAG — GeneXus

## Definición
Los **índices** aceleran el acceso a datos y garantizan unicidad e integridad referencial. Se definen sobre la **Table** (derivada de la Transaction), no dentro de la Transaction.

## Tipos y origen
- `Source`: `Automatic` (prefijo `I`: PK, FK; GeneXus los crea, **no** se editan) o `User` (prefijo `U`: índices propios).
- `Type`: `Duplicate` (por defecto) o `Unique`.
- El orden de los atributos define la precedencia de la clave; un atributo entre paréntesis es descendente (`(ProductRate)`).

## Reglas
- Crear solo índices de usuario justificados por una consulta real; evitar redundantes (costo en escrituras).
- No repetir atributos en un mismo índice; usar solo atributos de la tabla.
- Relación 1:1 por FK: índice de usuario `Unique` sobre los atributos FK.
- No hay prefijo `idx_` ni sintaxis `Index <nombre> (<atributos>)` dentro de la Transaction; esa forma no tiene fuente oficial.
- Herramienta: `table_manage_index` con `action`: `list` (lista los índices), `create` (crea un índice de usuario; `columns` separadas por coma, `isUnique` opcional) y `drop` (borra un índice de usuario). No hay acción `delete`. Ver `genexus-table-rag.md`.
- Los índices `I` (automáticos) no se crean, modifican ni borran con estas acciones.

## Fuente
Documentación oficial de GeneXus, objeto Table.
