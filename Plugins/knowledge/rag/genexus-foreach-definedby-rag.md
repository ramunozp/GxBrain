# For Each — cláusula "defined by" (navegación forzada por atributo)

> **Sintaxis básica del `For Each`:** la estructura completa (tabla base, `order`, `where`, `EndFor`) está documentada en `genexus-procedure-rag.md`. Este RAG cubre exclusivamente la cláusula `defined by`.

`defined by` es una cláusula VÁLIDA y real de GeneXus. Fuerza a que el recorrido lea una tabla
puntual, indicándola a través de uno o más atributos que permiten identificarla sin ambigüedad.
Además de `For Each`, aplica también al comando `New` y a los grupos de `Data Provider` — no es
exclusiva de `For Each`, aunque es donde más se usa.

## Sintaxis

`defined by` va como cláusula propia, en su propia línea, y **al final** de las cláusulas del
`For Each` — después de `Where`/`Order` si los hay, nunca pegado en la misma línea que
`For Each <Tabla>` ni antes de `Where`/`Order`. La sintaxis oficial es `defined by <Att1,...,AttN>`
— acepta una **lista** de atributos, no solo uno:

```genexus
For Each AsignacionViaje
    Where AsignacionViajeId = &pAsignacionViajeId
    Order AsignacionViajeId
    defined by AsignacionViajeId
    ...
EndFor
```

Ejemplo con más de un atributo en la misma cláusula (separados por coma):

```genexus
For Each Venta
    Where FechaVenta >= &pFechaDesde
    Order FechaVenta
    defined by VendedorId, SucursalId
    ...
EndFor
```

Error real reproducido (2026-07-21, GeneXus real, no interpretación): escribir
`For Each AsignacionViaje defined by AsignacionViajeId` (todo en la línea de cabecera) produce
`src0059: Expecting 'EndFor' command to close the 'For Each' block` apenas en la línea siguiente —
GeneXus no acepta `defined by` combinado en la cabecera del `For Each`, solo como cláusula aparte
al final.

## Requisito del atributo (corregido — verificado contra documentación oficial de GeneXus)

El o los atributos indicados en `defined by` NO necesitan ser clave ni pertenecer a un índice
único de la tabla — ese requisito es incorrecto, no lo exige la documentación oficial. El
requisito real es de **membresía sin ambigüedad**: el/los atributo(s) deben pertenecer a la tabla
extendida de la tabla que se quiere forzar como base, y no debe ser posible que ninguno de ellos
pertenezca también a otra tabla candidata — así GeneXus puede descartar el resto de las tablas
candidatas y quedarse con una sola. Un atributo secundario (no clave) sirve perfectamente si es
el único que "ancla" esa tabla entre las candidatas.

## Para qué sirve

Cuando el resto de los atributos del `For Each` no alcanza para que GeneXus determine sin
ambigüedad qué tabla recorrer (varias tablas extendidas mínimas contienen esos atributos, o se
quiere forzar una tabla base distinta de la que GeneXus elegiría por defecto), `defined by
<Att1,...,AttN>` fuerza la lectura de la tabla a la que pertenecen esos atributos sin ambigüedad.

## BaseTrn (GeneXus Evo3 en adelante)

Desde GeneXus Evo3 existe una forma más explícita y legible de nombrar la tabla, indicando
directamente la transacción/nivel a recorrer:

```genexus
For Each <Transaccion.Nivel>
    Where <condición>
    ...
EndFor
```

Esto NO es excluyente con `defined by` — se pueden combinar en el mismo `For Each` (nombrar la
tabla vía `BaseTrn` Y ADEMÁS forzar la ambigüedad con `defined by`, siempre que `defined by` quede
como última cláusula, en su propia línea, ver "Sintaxis" arriba). Cuando alcanza con nombrar la
tabla (sin necesidad de forzar atributos puntuales), `BaseTrn` tiene una ventaja y una desventaja
sobre agregar `defined by` de más, comparadas contra `defined by` (corregido — dato tomado de un
experimento de la comunidad, no de documentación oficial de GeneXus, verificar si se necesita
precisión mayor):

**ATENCIÓN: el nombre que va después de `For Each` SIEMPRE es el de la Transaction (`<Transaction>` o `<Transaction>.<Nivel>`), NUNCA el nombre físico de tabla en BD.** Las tools como `find_attribute_usage` y `get_transaction_levels` devuelven campos como `table` o `associatedTable` que contienen el nombre físico de la tabla (ej. `InvoiceLine`, `AsignacionViajeEntregas`) — esos valores NO son válidos para `For Each` y GeneXus los rechazará con el error `'<tableName>' is not a transaction or transaction level`. Usá siempre el nombre de Transaction y, para subniveles, la notación con punto separando Transaction y LevelName.
- Ventaja: la intención del código es explícita (no depende de que existan atributos puntuales que
  ancorren la tabla sin ambigüedad).
- Desventaja real de `BaseTrn`, no de `defined by`: al nombrar la transacción directamente, el
  objeto transacción queda referenciado en el código de forma que algunas herramientas de análisis
  (ej. KBDoctor) lo interpretan como si hubiera un `Call` a esa transacción, cuando no lo hay —
  complica el análisis de dependencias. `defined by` no tiene este problema porque no referencia el
  objeto transacción, solo atributos.
- Mejora de performance reportada (~20%) en navegación, y reducción de tiempo de build (~4% en un
  caso de KB grande) al usar `BaseTrn` en vez de `defined by` — dato de un experimento informal de
  un desarrollador de la comunidad (un solo caso medido), no un número garantizado por
  documentación oficial de GeneXus.

## Al proponer o corregir código con este patrón

- NO asumir que `defined by` es un comando inexistente — es real. NO exige que el atributo sea
  clave ni único en la tabla objetivo (corregido, ver "Requisito del atributo" arriba) — exige que
  identifique la tabla sin ambigüedad frente a las demás tablas candidatas.
- SIEMPRE agregarlo como cláusula propia en su propia línea, al final (después de `Where`/`Order`
  si los hay) — NUNCA pegado en la cabecera junto con `For Each <Tabla>` ni antes de `Where`/`Order`.
  Ver "Sintaxis" arriba y el error real reproducido ahí.
- Antes de agregarlo a un For Each existente, verificar contra la KB real (`get_transaction_attributes`)
  a qué tabla(s) pertenece el atributo elegido — si pertenece a más de una tabla candidata del
  mismo For Each, no sirve para desambiguar y hay que elegir otro atributo (o combinar varios, ver
  ejemplo con lista de atributos arriba).
- Si se agrega código nuevo y no hay un atributo claro que ancle la tabla sin ambigüedad, preferir
  `BaseTrn` (`For Each <Transaccion.Nivel>`) en vez de `defined by`.
