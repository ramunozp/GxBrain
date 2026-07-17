# Bitácora de cambios — GxBrain V3.1

| Fecha | Hora | Backup | Observación |
|-------|------|--------|-------------|
| 2026-07-01 | 09:38 | N/A (Debug) | Corrección de persistencia de estado del panel del chat — Plan: Bugs #1, #2, #4, #5 |
| 2026-07-01 | 09:50 | N/A (Debug) | Bug #2b: Pre-resolver connStr y coordinator en hilo UI — thread-safety de UIServices |

## Detalle de cambios (Build 1059)

### Bug #1 — IsPanelOpen=false al cerrar panel
- **GxBrainIePanel.cs**: Agregado `IDisposable`, método `Dispose()` y callback `OnDisposed`
- **GxBrainPackage.cs**: `CreateToolWindow` conecta `OnDisposed` → `SavePanelLayout(isOpen: false)`
- **GxBrainCommandManager.cs**: `ExecOpenIeChat` conecta `OnDisposed` para ambos branches (nuevo/existente)

### Bug #2 — Race condition TryAutoOpenPanel vs Start
- **GxBrainCoordinator.cs**: Expuesta propiedad `IsEngineReady`
- **GxBrainPackage.cs**: `OnCurrentModelChanged` usa `IsEngineReady` con timeout de 2 minutos (antes: loop fijo de 6s sobre `IsRunning`)

### Bug #4 — Doble envío initHistory
- **GxBrainCoordinator.cs**: Flag `_historySentToIe` evita que `PushHistoryToActive` reenvíe el historial si ya fue enviado en `OnPanelReady`

### Bug #5 — _currentIePanel no asignado desde ExecOpenIeChat
- **GxBrainCommandManager.cs**: Nuevo callback `_onPanelCreated` notifica al Package cuando se crea/reutiliza un panel
- **GxBrainPackage.cs**: Callback `onPanelCreated` setea `_currentIePanel`

## Detalle de cambios (Build 1060)

### Bug #2b — Thread-safety: UIServices no se accede desde background
- **GxBrainPackage.cs**: `OnCurrentModelChanged` ahora resuelve `connStr` y llama `EnsureCoordinator` en el hilo UI antes del `Task.Run`. El lambda solo espera `IsEngineReady` y lee la BD (thread-safe).
- **GxBrainPackage.cs**: `TryAutoOpenPanel()` renombrado a `TryAutoOpenPanelWithConnStr(connStr, envPath)` — recibe parámetros pre-resueltos, sin acceso a `UIServices`.
