# AGENTS.md — GxBrain V3.1

Plugin DLL para GeneXus 18 (MEF/AbstractPackageUI, .NET 4.8, x86).

## Build

```powershell
cd Y:\GxBrain\V3.1\Plugins
.\Build-GxBrain.ps1                  # Debug (incrementa build number)
.\Build-GxBrain.ps1 -DoBackup        # Debug + backup (sin compilar Release)
.\Build-GxBrain.ps1 -Config Release  # Release + backup automàtico (SOLO si el usuario lo pide)
```

- **Release (-Config Release) SOLO se usa cuando el usuario lo pide explicitamente.** Nunca por decision propia.
- Para solo respaldar sin compilar Release, usar `-DoBackup` en Debug.
- **Cada 10 builds compilados en la sesión, hacer backup con `Backup-Plugins.ps1`** (`.\Backup-Plugins.ps1 -Comment "..."` desde `Plugins/`) — llevar la cuenta de builds propia (no depende del número absoluto de `GxBrainBuild`) y disparar el backup automáticamente al llegar al 10º, 20º, etc., sin esperar a que el usuario lo pida.

- Binario: `Plugins/src/nexus/GxBrain.Nexus.Panel/bin/{Config}/net48/GxBrain.dll`
- Post-build: copia DLLs + knowledge a `Plugins/DEPLOY/GxBrain/`

## Estructura de proyectos

```
Plugins/src/
├── shared/           # Core (interfaces, sin deps externas), Logging (NLog), Memory (SQL Server FTS)
├── cortex/           # Armado de contexto para el LLM (ContextService + ~20 sub-componentes)
├── nexus/            # Plugin (Coordinator, Mcp: server MCP/DiffBuilder/ExecutionEngine/RollbackManager/PhaseOrchestrator), Panel, Tools (71 tools GeneXus + 6 condicionales), Connect
└── sentinel/        # SentinelSvc + DryRunEngine — validación y auto-corrección (máx 5 ciclos)
```

## Reglas no negociables

1. **Sin estado global/estático** — `SessionContext` siempre como parámetro
2. **Sin catch sin log** — todo `catch` debe llamar `Log.Error()` o `Log.Warn()`
3. **No ejecutar `genexus.exe /Install`** ni copiar DLLs automáticamente
4. ** usar tono neutro ** - jamas usar tono argentino
5. ** no asumir ** - sirempre verificar el fuente y no asumir.
6. ** texto plano** - siempreresponder en texto plano
7. ** preservar código existente ** - al modificar con set_part_content, preservar TODO el contenido existente (comentarios, estructura, líneas no modificadas). Solo cambiar lo que el usuario pidió explícitamente.
8. ** responder preguntas explícitamente ** - cuando el usuario hace una pregunta, responder la pregunta en forma directa y concreta. No divagar, no elaborar. Solo lo que se preguntó, ni más ni menos.

## SDK GeneXus

- **SDK Artech 18.14.5** (NuGet feed `genexus-build-sdk`, `GxBrainSdkVersion` en `GxBrain.props`)
- `PrivateAssets="all"` — runtime lo provee `genexus.exe`, no copiar al DEPLOY
- **No llamar `ArtechContext.Initialize()`** — el Plugin Framework lo hace automáticamente
- APIs que NO existen en esta build: `UIServices.GetService<T>()`, `EditorService.RegisterEditor()`, `IGxEditorService`

## Conexión KB

```csharp
string connStr = currentKB.KBStorage.ConnectionString;           // KB database
string dsConnStr = model.Environment.TargetDataStore.ConnectionString;  // DataStore ambiente
```

## Parts por tipo de objeto

| Tipo | Source | Rules | Events | Variables | Table | Index | WebForm | Form | SDT |
|------|--------|-------|--------|-----------|-------|-------|---------|------|-----|
| Transaction | — | ✓ | ✓ | ✓ | ✓ | ✓ | — | — | — |
| WebPanel | — | ✓ | ✓ | ✓ | — | — | ✓ | — | — |
| Panel | — | ✓ | ✓ | ✓ | — | — | — | ✓ | — |
| Procedure | ✓ | ✓ | — | ✓ | — | — | — | — | — |
| SDT | — | — | — | — | — | — | — | — | ✓ |
| Table | — | — | — | — | ✓ | ✓ | — | — | — |

## Eventos — Formato obligatorio

Sin esto, `Save()` retorna false:
```
"\nEvent 'NombreEvento'\n\t[código]\nEndEvent\n"
```


## Rutas SDK

| Variable | Valor |
|----------|-------|
| `GX_PROGRAM_DIR` | `C:\GeneXus\18` |
| `GX_SDK_DIR` | `C:\GeneXus\GeneXus18PlatformSDK` |

## Documentación

- Arquitectura completa: `GxBrain-Diccionario-y-Diagramas.md`
- Docs RAG: `Plugins/knowledge/rag/*.md`
- Skills: `Plugins/knowledge/skill/`

---

## Verificación de lectura

Al iniciar una sesión en el chat de GeneXus o en el terminal, confirmar que este documento fue leído escribiendo: "AGENTS.md leído — reglas y restricciones cargadas."
