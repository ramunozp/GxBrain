<!-- creado por RAMP -->
# Object History RAG

## Tool disponible

| Tool | Cuando usar |
|------|-------------|
| `get_object_history` | Usuario pregunta por historial, cambios, modificaciones de un objeto GeneXus |

## Parametros

- `objectName` (string, requerido): nombre del objeto en la KB
- `objectType` (string, requerido): Transaction, WebPanel, Procedure, SDT, Panel, etc.
- `max_results` (int, opcional, default 20)

## Ejemplos de invocacion

Trigger: "muéstrame el historial de la transacción Facturas"
→ `get_object_history(objectName="Facturas", objectType="Transaction")`

Trigger: "quién modificó el WebPanel LoginWP"
→ `get_object_history(objectName="LoginWP", objectType="WebPanel")`

Trigger: "cuándo se cambió el procedimiento CalcularTotal"
→ `get_object_history(objectName="CalcularTotal", objectType="Procedure")`

## Formato de respuesta

Para recuperar una versión con `get_object_version`, usa el campo `versionId` (EntityVersionId). `entryId` identifica la entrada del historial y no se pasa a `get_object_version`.

```json
{
  "objectName": "Facturas",
  "objectType": "Transaction",
  "historyCount": 3,
  "history": [
    {
      "timestamp": "2026-06-03 22:15:00",
      "operation": "Update",
      "userId": "admin",
      "source": "(sin fuente)",
      "entryId": 142,
      "versionId": 3,
      "versionName": null,
      "versionComment": null
    }
  ]
}
```

## Operaciones posibles

| Valor | Significado |
|-------|-------------|
| `Insert` | Objeto creado |
| `Update` | Objeto modificado |
| `Delete` | Objeto eliminado |

## Nota importante

Si `historyCount` es 0, la KB puede no tener historial habilitado o el objeto no tiene cambios registrados. Informar al usuario.

## Keywords
historial, history, modificaciones, cambios, quien, cuando, objeto, get_object_history, Insert, Update, Delete
