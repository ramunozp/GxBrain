<!-- creado por RAMP -->
---
depends_on: [genexus-attribute-rag.md, genexus-events-rag.md, genexus-formula-rag.md, genexus-rules-rag.md]
---
# Transaction RAG — GeneXus

## Definición
Una Transaction representa una entidad del mundo real mapeada a una o más tablas en base de datos. GeneXus normaliza automáticamente a 3NF.

## Sintaxis
```text
Transaction <name>
{
    <attributes>
    #Rules
        <rules>
    #End
    #Events
        <events>
    #End
    #Variables
        <variables>
    #End
    #Properties
        BusinessComponent = true
    #End
}
```

## Relaciones
- **STRONG**: FK entre Transactions separadas
- **WEAK**: Sublevel dentro de la misma Transaction

## For Each sobre un nivel subordinado (sublevel)
Un nivel subordinado NUNCA se itera con un `For Each` propio e independiente. Siempre va ANIDADO dentro del `For Each` del nivel padre, referenciado como `<Transaction>.<NivelName>` (con punto):

```genexus
For each Invoice
    For each Invoice.Line
        // procesar cada línea del nivel subordinado
    Endfor
Endfor
```

El nombre a usar en el `For Each` anidado es el `levelName` que devuelve `get_transaction_levels` (NO el `associatedTable`). Confirmar SIEMPRE con `get_transaction_levels` antes de escribir este patrón.

**CRÍTICO: NUNCA uses el nombre de tabla física** (el campo `table` o `associatedTable` de las tools) directamente en un `For Each`. Ese nombre (ej. `InvoiceLine`, `AsignacionViajeEntregas`) es el nombre de la tabla en base de datos y GeneXus lo rechazará con el error `'<tableName>' is not a transaction or transaction level`. Usa siempre el nombre de Transaction (`Invoice`) o la notación con punto (`Invoice.Line`).

## Convenciones
- PK: `<TransactionName>Id*`. `create_object` la crea sola como clave de la Transaction. No agregues una segunda clave ni la quites: la Transaction necesita al menos un atributo con `*`. Para ajustar tipo o descripción de esa clave, usa `add_transaction_attribute` con `isPrimaryKey: true` sobre el mismo nombre (la herramienta actualiza el existente) [código de la tool; referencia de Transaction].
- Autonumber (`Autonumber = 'True'`): solo en claves de primer nivel de tipo `Numeric(X.0)`. Las claves de subnivel se numeran con la regla `Serial`.
- FK: `<ReferencedTransaction>Id`
- Descripción: un atributo con `!` (como máximo uno).

## Restricciones de creación programática (SDK)
- Una Transaction no puede guardarse sin al menos un atributo clave en su estructura.
- Patrón correcto: crear el atributo global con `Attribute.Create(model)`, agregarlo con `Structure.Root.AddAttribute(attr)`, marcar `trnAttr.IsKey = true`, luego `Save()`.

## Business Component (BC)
- Un BC no es un tipo independiente. Es una Transaction con `BusinessComponent = true`.
- Para habilitar: `transaction.SetPropertyValue("idISBUSINESSCOMPONENT", true); transaction.Save();`
- `IsBusinessComponent` del SDK es de solo lectura; usar siempre `SetPropertyValue`.

## Eventos de sistema en Transaction
- Sección `#Events`: `Start`, `After Trn`, `Exit`, `TrackContext`, `OnMessage` y eventos propios `'Nombre'`.
- `Insert`, `Update` y `Delete` como eventos solo en Dynamic Transactions (`UsedTo = "Retrieve Data"`).
- Las reglas con `on BeforeInsert`, `on AfterUpdate`, etc. van en `#Rules`, no en `#Events` (ver `genexus-rules-rag.md`).

## Reglas de disparo en Transactions (resumen)
- Cuándo se evalúa cada regla (`Default`, asignaciones, `Error`, `Serial`, `on <evento>`), con URL y estado de cada afirmación: ver `genexus-rules-rag.md`, sección «Cuándo se dispara cada regla (Transaction)».
- Resumen: las reglas se disparan por dependencia de datos y no por orden de escritura; `Default` solo corre en Insert; `Error` bloquea el guardado.
- Valor propuesto desde otra tabla que el usuario puede ajustar: regla `Default(<att>, <att inferido>);` y prueba en la KB, en «Valor propuesto desde otra tabla» de `genexus-rules-rag.md`.
- Valor anterior (`GetOldValue`), `Serial` y `dependencies`: ver `genexus-rules-rag.md`.

