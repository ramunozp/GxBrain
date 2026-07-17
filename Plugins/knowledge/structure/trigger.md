# Trigger — Estructura en GeneXus 18

## Definición
Los Triggers son eventos automáticos que GeneXus ejecuta al confirmar cambios en una Transaction (insert, update, delete). Se definen en la sección `#Rules` del objeto Transaction.

## Triggers de Transaction

| Trigger | Cuándo se ejecuta |
|---------|-------------------|
| `BeforeInsert` | Antes de insertar un registro nuevo |
| `BeforeUpdate` | Antes de actualizar un registro existente |
| `BeforeDelete` | Antes de eliminar un registro |
| `AfterInsert` | Después de insertar un registro nuevo |
| `AfterUpdate` | Después de actualizar un registro existente |
| `AfterDelete` | Después de eliminar un registro |
| `AfterComplete` | Al finalizar la transacción (todos los niveles) |

## Sintaxis en #Rules

```genexus
// BeforeInsert
On BeforeInsert
    &Auditoria.Accion = 'I'
    &Auditoria.Fecha  = Today()
EndOn

// AfterUpdate
On AfterUpdate
    Call(ProcAuditoriaCambios, &ClienteId, 'U')
EndOn

// BeforeDelete — validación antes de borrar
On BeforeDelete
    If &ClientePedidos > 0
        Msg('No se puede eliminar: tiene pedidos activos')
        Return
    EndIf
EndOn
```

## Reglas estructurales

- Se declaran en la sección `#Rules` de la Transaction
- No tienen SourcePart propio; son parte del RulesPart
- Pueden llamar Procedures externos con `Call()`
- Pueden usar variables locales de la Transaction
- Se ejecutan en orden dentro del ciclo de vida de la transacción

## Parts SDK relacionados
- `RulesPart` — contiene los triggers y reglas de negocio
- `EventsPart` — eventos interactivos (Start, After Trn, Exit)

## Diferencia con Events
- **Triggers** (`On BeforeInsert`, etc.): automáticos al confirmar datos
- **Events** (`Event Start`, `Event After Trn`): interactivos en la UI de la Transaction

## Referencias
- Standard: `knowledge/standards/transaction_standard.md`
- Skill: `knowledge/skill/genexus-triggers.md`
