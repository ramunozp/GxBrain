# GxBrain.GxTools — Contexto para agentes AI

## Propósito

Proyecto que interactúa **directamente** con GeneXus 18 vía SDK Artech. Contiene las 33 tools que el McpBridge expone al LLM. Todas las tools son stubs en Etapa 1: compilan, loguean correctamente y retornan `ToolResult.Fail("pendiente Etapa 1")`.

## Estructura de carpetas

```
GxBrain.GxTools\
├── Infrastructure\
│   ├── GeneXusLocator.cs      ← detecta ruta GeneXus: env → registry → paths
├── ObjectManagement\
│   ├── GxObjectManager.cs     ← fachada IGxToolsService (session-scoped)
│   ├── ObjectCreator.cs       ← stub
│   ├── ObjectSearcher.cs      ← stub
│   ├── ObjectUpdater.cs       ← stub
│   └── ObjectDeleter.cs       ← stub
└── Tools\
    ├── Registry\
    │   ├── KbObjectPartRegistry.cs  ← FUENTE DE VERDAD: qué Parts tiene cada tipo
    │   ├── ToolRegistry.cs          ← registra las 46 tools, filtra por tipo/part
    │   └── GxPart (clase interna)   ← constantes: SourcePart, RulesPart, etc.
    ├── Base\
    │   └── KbToolBase.cs            ← clase base: logging, validación, helpers
    ├── Ide\          (2 tools)
    ├── Navigation\   (7 tools)
    ├── Parts\        (10 tools: 5 lectura + 5 escritura)
    ├── Crud\         (4 tools)
    ├── Transaction\  (4 tools)
    └── Sdt\          (4 tools)
```

## Patrón de una tool

```csharp
public class MiToolTool : KbToolBase
{
    public override string Name => "mi_tool";
    public override string Description => "...";
    public override IReadOnlyList<ToolParameter> Parameters => Params(
        Required("objectName", "string", "Nombre del objeto"),
        Optional("maxResults", "integer", "Máximo de resultados", 50)
    );
    public override IReadOnlyList<string> ApplicableTypes =>
        new List<string> { "Procedure", "WebPanel" };  // null = todos los tipos
    public override string RequiredPart => GxPart.Source;  // null = sin requisito

    protected override ToolResult ExecuteCore(SessionContext session,
        IReadOnlyDictionary<string, object> parameters)
    {
        string name = GetString(parameters, "objectName");
        Log.Info($"[Sesión {session.SessionId}] Ejecutando mi_tool para '{name}'.");
        try
        {
            // TODO Etapa 1:
            // var model = KnowledgeBaseService.CurrentKB.DesignModel;
            // ...
            throw new NotImplementedException("mi_tool pendiente Etapa 1.");
        }
        catch (NotImplementedException ex)
        {
            Log.Warn(ex.Message);
            return ToolResult.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error($"Error en mi_tool para '{name}'.", ex);
            throw;  // KbToolBase re-lanza como ToolResult.Fail
        }
    }
}
```

## Reglas críticas

- **Toda tool registra en `ToolRegistry.RegisterAll()`** — si se agrega una tool, se registra ahí
- **`ApplicableTypes = null`** → la tool aplica a todos los tipos
- **`RequiredPart != null`** → `KbToolBase` valida automáticamente que el objeto tiene ese Part antes de llamar `ExecuteCore`
- **Nunca acceder SDK sin primero verificar con `KbObjectPartRegistry`**
- **`KbObjectPartRegistry` es estático** — no requiere KB abierta para consultar qué Parts tiene un tipo

## Llamadas SDK esperadas en Etapa 1

```csharp
// Acceso al modelo de diseño
var kb = KnowledgeBaseService.CurrentKB;
var model = kb.DesignModel;

// Obtener un objeto por nombre y tipo
var obj = KBObject.Get(model, new KBObjectKey(type, name));

// Obtener un Part
var srcPart = obj.Parts.Get<SourcePart>();
string code = srcPart?.Source ?? "";

// Guardar
obj.Save();
```

Los TODOs en cada tool muestran la llamada SDK exacta esperada — usar como guía al implementar Etapa 1.
