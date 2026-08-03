<!-- creado por RAMP -->
---
depends_on: [genexus-attribute-rag.md, genexus-events-rag.md, genexus-formula-rag.md, genexus-rules-rag.md]
---
# Transaction RAG — GeneXus

## Definición
Una Transaction representa una entidad del mundo real mapeada a una o más tablas en base de datos. GeneXus normaliza automáticamente a 3NF.

## Sintaxis
```genexus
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

**CRÍTICO: NUNCA uses el nombre de tabla física** (el campo `table` o `associatedTable` de las tools) directamente en un `For Each`. Ese nombre (ej. `InvoiceLine`, `AsignacionViajeEntregas`) es el nombre de la tabla en base de datos y GeneXus lo rechazará con el error `'<tableName>' is not a transaction or transaction level`. Usá siempre el nombre de Transaction (`Invoice`) o la notación con punto (`Invoice.Line`).

## Convenciones
- PK: `<TransactionName>Id*` (AUTOMÁTICA e INMUTABLE — NUNCA la agregues ni la remuevas)
- FK: `<ReferencedTransaction>Id`
- Descripción: un atributo con `!`

## Restricciones de creación programática (SDK)
- Una Transaction no puede guardarse sin al menos un atributo clave en su estructura.
- Patrón correcto: crear el atributo global con `Attribute.Create(model)`, agregarlo con `Structure.Root.AddAttribute(attr)`, marcar `trnAttr.IsKey = true`, luego `Save()`.

## Business Component (BC)
- Un BC no es un tipo independiente. Es una Transaction con `BusinessComponent = true`.
- Para habilitar: `transaction.SetPropertyValue("idISBUSINESSCOMPONENT", true); transaction.Save();`
- `IsBusinessComponent` del SDK es de solo lectura; usar siempre `SetPropertyValue`.

## Referencias
- Fuente oficial: `nexa/references/object-transaction.md`
