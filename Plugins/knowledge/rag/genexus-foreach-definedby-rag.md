# For Each — cláusula "defined by" (navegación forzada por atributo)

> **Sintaxis básica del `For Each`:** la estructura completa (tabla base, `order`, `where`, `EndFor`) está documentada en `genexus-procedure-rag.md`. Este RAG cubre exclusivamente la cláusula `defined by`.

`defined by` fuerza a que el recorrido lea una tabla puntual, indicándola a través de uno o más atributos que
permiten identificarla sin ambigüedad. GeneXus 16 lo acepta en `For Each`, al final de las cláusulas.

## Sintaxis

`defined by` va como cláusula propia, en su propia línea, y **al final** de las cláusulas del
`For Each` — después de `Where`/`Order` si los hay, nunca pegado en la misma línea que
`For Each <Tabla>` ni antes de `Where`/`Order`. Sintaxis: `defined by <Att1,...,AttN>`
— acepta una **lista** de atributos, no solo uno:

```genexus
For Each AsignacionViaje
    Order AsignacionViajeId
    Where AsignacionViajeId = &pAsignacionViajeId
    defined by AsignacionViajeId
    // código
EndFor
```

Ejemplo con más de un atributo en la misma cláusula (separados por coma):

```genexus
For Each Venta
    Order FechaVenta
    Where FechaVenta >= &pFechaDesde
    defined by VendedorId, SucursalId
    // código
EndFor
```

Error real reproducido (2026-07-21, GeneXus real, no interpretación): escribir
`For Each AsignacionViaje defined by AsignacionViajeId` (todo en la línea de cabecera) produce
`src0059: Expecting 'EndFor' command to close the 'For Each' block` apenas en la línea siguiente —
GeneXus no acepta `defined by` combinado en la cabecera del `For Each`, solo como cláusula aparte
al final.

## Requisito del atributo

El o los atributos indicados en `defined by` NO necesitan ser clave ni pertenecer a un índice
único de la tabla (la documentación de `For each` revisada no exige eso). El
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

## Nivel de transacción: `For each <Transaccion>.<Nivel>`

La referencia oficial documenta apuntar a un sublevel con punto, sin cláusula extra:

```genexus
For each Purchase.PurchaseItem
    Where ProductId = &pProductId
    // código
EndFor
```

Cuando basta con nombrar el nivel, usa esta forma en vez de `defined by`. El nombre que va después de `For each`
es el de la Transaction (o `Transaction.Nivel`), **nunca** el nombre físico de la tabla en BD. Obtén el nombre del nivel
con `get_transaction_levels`.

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
  `For each <Transaccion>.<Nivel>` en vez de `defined by`.

## Cláusulas de For Each

**Orden obligatorio:** `Order` → `Where` → `Defined by`. Un `Order` después de `Where`, o un `Defined by` antes de `Where`, es error de sintaxis (`src0059`).

Forma general: `For each <Transacción> [Skip] [Count] [Order] [Unique] [Where] ... [When duplicate] ... [When none] ... EndFor`.

**Orden descendente:** se indica con paréntesis, no con `Desc`.
```genexus
For each Entity
    Order (Amount)                // Z a A
    // código
EndFor
```

**Condición con activación:** `Where <cond> when <constraint>`.
```genexus
For each Product
    Where ProductCategory = &SelectedCategory when NOT &SelectedCategory.IsEmpty()
    // código
EndFor
```

**Existencia de un registro:** `When none` se ejecuta una vez si ningún registro cumple la condición.
```genexus
For each Cliente
    Where ClienteId = &pClienteId
    &existe = True
When none
    &existe = False
EndFor
```

**Duplicados:** `When duplicate` se ejecuta solo ante conflicto de clave candidata.

**Contar y sumar:** con un acumulador dentro del bucle, `&n += 1` y `&total += Amount`. Las fórmulas `Count(<att>, <cond>, <default>)` y `Sum(...)` son de atributo (ver `genexus-formula-rag.md`), no de `For each`.

**Corte de control:** `N + 1` `For each` anidados para N cortes (referencia, sección "Control break").

**No existe:** un bloque `When <condición>` dentro del cuerpo. `when` solo sirve como condición de activación en `Where` u `Order`, y `When none` / `When duplicate` como bloques.
