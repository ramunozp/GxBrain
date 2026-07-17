# GxBrain.Core — Contexto para agentes AI

## Propósito

Proyecto base sin dependencias externas (solo `Newtonsoft.Json`). Define los contratos y modelos que comparten todos los demás proyectos. **Nunca** agregar referencias a SDK Artech ni a GeneXus aquí.

## Contratos clave

### `IKbTool` — contrato de toda tool MCP
```csharp
public interface IKbTool
{
    string Name { get; }                                // identificador snake_case para MCP
    string Description { get; }                        // visible al LLM
    IReadOnlyList<ToolParameter> Parameters { get; }   // schema de entrada
    IReadOnlyList<string> ApplicableTypes { get; }     // null = todos los tipos
    string RequiredPart { get; }                       // null = sin requisito de Part
    ToolResult Execute(SessionContext session, IReadOnlyDictionary<string, object> parameters);
}
```

### `ToolResult` — resultado uniforme de toda tool
```csharp
ToolResult.Ok(data)               // éxito con datos
ToolResult.Fail("mensaje")        // error controlado
ToolResult.NotApplicable("razón") // la tool no aplica en este contexto
result.ToJson()                   // serializa para MCP
```

### `SessionContext` — aislamiento por instancia de GeneXus
```csharp
public class SessionContext
{
    public string SessionId { get; }   // GUID único por instancia GeneXus
    // conexión KB, estado de sesión, etc.
}
```
**Regla**: `SessionContext` siempre se pasa como parámetro, nunca en campo estático.

### `ToolParameter` — descriptor de parámetro
```csharp
public class ToolParameter
{
    public string Name { get; }
    public string Type { get; }          // "string", "integer", "boolean"
    public string Description { get; }
    public bool Required { get; }
    public IReadOnlyList<string> AllowedValues { get; }
    public object DefaultValue { get; }
}
```

## Interfaces de servicio (contratos entre capas)
| Interfaz | Implementa | Descripción |
|----------|-----------|-------------|
| `IGxToolsService` | `GxObjectManager` | CRUD de objetos KB |
| `IMemoryService` | `MemoryRepository` | Historial FTS + memoria de sesiones |
| `ICacheService` | `CacheRepository` | Caché hash-based de respuestas LLM |
| `IKbTool` | todas las tools | Contrato de tool MCP |
