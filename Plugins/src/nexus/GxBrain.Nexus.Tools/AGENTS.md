# GxBrain.Nexus.Tools — Contexto para agentes AI

## Propósito

Tools que GxBrain expone al LLM por MCP. Es el proyecto que habla **directamente** con GeneXus (SDK Artech): GeneXus 18
por NuGet y GeneXus 16 contra las DLL instaladas (`Build-GxBrain.ps1 -Gx 16`, constante `GX16`).

`ToolRegistry` registra hasta 94 tools. Las de papelera (3), memoria (3) y login (4) solo se registran si existe su servicio.

## Estructura de carpetas

```
GxBrain.Nexus.Tools\
├── Infrastructure\   GeneXusLocator: detecta la ruta de GeneXus
├── Context\          lectores de la KB que usa Cortex (KbReader, patrones, contenido de objetos)
├── Extensions\       extensiones de KBObject, incluidas las de compatibilidad GX16
├── Gx16\             mensajes de lo que no existe en GeneXus 16
├── Login\            login con GitHub (device flow, credencial de Windows, renovación de token)
└── Tools\
    ├── Base\         KbToolBase
    ├── Registry\     ToolRegistry y KbObjectPartRegistry (fuente de verdad: qué parts tiene cada tipo)
    └── Crud, Parts, Navigation, Sdt, Transaction, Patterns, Design, UiTools, Xpz, Ide,
        History, Memory, RecycleBin, Documentation, Exo, LoginTools
```

## Patrón de una tool

Ejemplo real y corto: `Tools\Navigation\CheckObjectExistsTool.cs`.

- Hereda de `KbToolBase`, nunca implementa `IKbTool` directamente.
- Define `Name`, `Description`, `Parameters` (con `Params`, `Required`, `Optional`) y `ExecuteCore`.
- Obtiene el modelo con `GetCurrentModel()` (null = no hay KB activa) y el objeto con `FindObject(model, nombre, tipo)`.
- Devuelve `ToolResult.Ok(...)` o `ToolResult.Fail(...)`.

## Reglas críticas

- **`IsReadOnly` es `true` por defecto**: toda tool que modifica la KB debe sobrescribirlo con `false`.
- **Toda tool se registra en `ToolRegistry.RegisterAll()`**. Las internas, ocultas al LLM, con `RegisterInternal`.
- **`ApplicableTypes = null`** significa que aplica a todos los tipos.
- **Declarar `RequiredPart` no valida nada en `Execute`**: llamar a `ValidatePart(tipo, part)` antes de acceder al SDK.
- **Sin `catch` sin log**: registrar con `Log.Error` o `Log.Warn`. `KbToolBase` convierte la excepción en `ToolResult.Fail`.
- **`SessionContext` siempre por parámetro**, nunca estático.
- Si una API no existe en GeneXus 16, separarla con `#if GX16` y responder con un mensaje de `Gx16Support`.
