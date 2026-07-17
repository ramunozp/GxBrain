<!-- creado por RAMP -->
# Session Memory RAG

## Tools disponibles

| Tool | Cuándo usar |
|------|-------------|
| `get_recent_history` | Usuario pide repetir, últimas acciones, "lo mismo de antes" |
| `search_history` | Usuario referencia algo específico dicho antes en la sesión |

## Parámetros

### get_recent_history
- `count` (int, opcional, default 5, máx 20): número de interacciones a retornar

### search_history
- `query` (string, requerido): término FTS a buscar
- `max_results` (int, opcional, default 5): límite de resultados

## Ejemplos de invocación

Trigger: "repite la última petición"
→ `get_recent_history(count=1)`

Trigger: "busca cuando hablamos de la transacción Facturas"
→ `search_history(query="Facturas")`

Trigger: "¿qué exporté antes?"
→ `search_history(query="export")`

## Formato de respuesta

```json
{
  "count": 1,
  "history": [
    {
      "id": 42,
      "prompt": "exporta todos los objetos a un solo xpz en D:\\Trabajo\\tmp",
      "response": "...",
      "objectType": null,
      "createdAt": "2026-06-03 10:45:00"
    }
  ]
}
```

## Keywords
historial, sesión, repetir, recordar, última petición, get_recent_history, search_history, memoria, FTS, conversación
