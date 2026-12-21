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
- No hay prefijo `idx_` ni sintaxis `Index <nombre> (<atributos>)` dentro de la Transaction; esa forma de versiones anteriores no tenía fuente.
- Herramienta: `table_manage_index`. Ver `genexus-table-rag.md`.

## Fuente
Nexa `object-table.md` (sección INDEX).
