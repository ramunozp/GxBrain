<!-- creado por RAMP -->
# Table RAG — GeneXus

## Definición
Una `Table` es la estructura física de persistencia **derivada** de una Transaction (una tabla por Transaction y por nivel). No se crea ni se edita directamente: la lista de atributos se deriva de la Transaction dueña; lo único editable son los **índices de usuario**.

## Nombres
- Transaction de un nivel `Country` → tabla `Country`.
- Transaction `Company` con nivel `Branch` → tablas `Company` y `CompanyBranch` (la clave del nivel interno incluye la del externo).

## Atributos (marcas)
`*` clave primaria, `!` descripción, `?` admite nulos.

## Índices
- Nombres: prefijo `I` = automático (creado por GeneXus: PK, FK; **nunca** crearlos ni modificarlos), prefijo `U` = de usuario (único editable).
- Tipo: `Duplicate` (por defecto) o `Unique`. Un índice `Unique` representa una restricción de clave candidata.
- El orden de los atributos define la precedencia de la clave; un atributo entre paréntesis indica orden descendente.
- Reglas: no duplicar atributos dentro de un índice, usar solo atributos de la tabla, no crear índices redundantes (cada uno encarece las escrituras) y crear un índice `Unique` de usuario sobre la FK cuando la relación es 1:1.

## Herramienta
`table_manage_index` gestiona índices de usuario de una tabla con `action`: `list`, `create` o `drop`. El borrado es `drop`; no existe `delete`.

## Fuente
Documentación oficial de GeneXus, objeto Table.
