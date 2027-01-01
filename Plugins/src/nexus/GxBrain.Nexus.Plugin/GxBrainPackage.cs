using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using NLog;
using Artech.Architecture.Common;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Architecture.Common.Packages;
using Artech.Architecture.Common.Services;
using Artech.Architecture.UI.Framework.Controls;
using Artech.Architecture.UI.Framework.Packages;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Plugin.Commands;

namespace GxBrain.Nexus.Plugin
{
    [System.Runtime.InteropServices.Guid("4D3DBF74-0B2F-451C-9170-EDBB82D37D3D")]
    public partial class GxBrainPackage : AbstractPackageUI
    {
        static GxBrainPackage()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var assemblyName = new AssemblyName(e.Name).Name;
                var baseDir      = Path.GetDirectoryName(typeof(GxBrainPackage).Assembly.Location);
                var deployPath   = Path.Combine(baseDir, "GxBrain", assemblyName + ".dll");
                if (File.Exists(deployPath)) return Assembly.LoadFrom(deployPath);
                var localPath    = Path.Combine(baseDir, assemblyName + ".dll");
                if (File.Exists(localPath)) return Assembly.LoadFrom(localPath);
                return null;
            };
            // Sin bitácora temprana al %temp%: el log se configura en {environment}/web/GxBrain/logs
            // cuando se resuelve la KB (NLogConfigurator.InitializeForKb).
        }

        public override string Name => "GxBrain";
        public static   Guid   guid =  typeof(GxBrainPackage).GUID;

        private GxBrainCoordinator _coordinator;
        private string _lastKbPath;
        private string _currentEnvPath;
        private bool _panelManuallyClosed;
        private System.Windows.Forms.IMessageFilter _closeFilter;
        private System.Windows.Forms.Form _mainForm;
        private GxBrainIePanel _currentIePanel;

        // Ventana principal de GeneXus y su hilo de UI, capturados en Initialize (que corre
        // SIEMPRE en el hilo de UI). Sirven de respaldo para marshalar trabajo al hilo correcto
        // cuando abrimos ventanas (ej. el diff): AddMdiToolWindow toca la MainWindow y solo puede
        // tocarse desde este hilo. Ver GxBrainCoordinator.DispatchToUi.
        // OJO: en Initialize la colección OpenForms puede estar vacía → UiMainForm queda null.
        // Por eso el dispatch busca un Control vivo AL MOMENTO de abrir el diff, no aquí.
        public static System.Windows.Forms.Form UiMainForm { get; private set; }
        public static int UiThreadId { get; private set; }

        // Contexto de UI de GeneXus (hilo principal). Se setea la primera vez que un panel lo
        // captura sobre el hilo de UI y NO se limpia: el hilo vive toda la sesión del IDE, así
        // que sigue válido aunque el panel se cierre o el coordinator se reinicie por cambio de KB.
        public static System.Threading.SynchronizationContext UiSyncContext { get; set; }

        public override void Initialize(IGxServiceProvider services)
        {
            base.Initialize(services);
            SetIeEmulationMode();
            GxBrainPanel.FormIsClosed = false;
            var log = GxLogger.For<GxBrainPackage>();
            log.Info("GxBrainPackage.Initialize: iniciando.");

            // Cargar switches de diagnóstico (diagnostic.json junto a opencode.json)
            var assemblyDir = System.IO.Path.GetDirectoryName(typeof(GxBrainPackage).Assembly.Location) ?? string.Empty;
            var gxBrainDir  = System.IO.Path.Combine(assemblyDir, "GxBrain");
            GxBrain.Core.DiagnosticConfig.Load(gxBrainDir);
            log.Info($"[Diagnostic] DisableCoordinatorStart={GxBrain.Core.DiagnosticConfig.DisableCoordinatorStart}");

            // DevExpress llama Form.Close() directo desde el botón X — WM_CLOSE nunca se postea
            // en la queue, así que AddMessageFilter no intercepta. FormClosing sí dispara en
            // Form.Close() ANTES de que WinForms destruya la jerarquía de controles.
            try
            {
                _mainForm = System.Windows.Forms.Application.OpenForms.Count > 0
                    ? System.Windows.Forms.Application.OpenForms[0]
                    : null;
                // Initialize corre en el hilo de UI: capturar ventana principal + id de hilo
                // como respaldo confiable para marshalar (ej. abrir el diff). Ver ShowDiffBlocking.
                UiMainForm  = _mainForm;
                UiThreadId  = System.Threading.Thread.CurrentThread.ManagedThreadId;
                // Initialize corre en el hilo de UI → este contexto marshalla al hilo correcto.
                // Respaldo: si más adelante un panel captura uno, lo reemplaza (mismo hilo).
                if (UiSyncContext == null)
                    UiSyncContext = System.Threading.SynchronizationContext.Current;
                log.Info($"[Initialize] UI thread capturado: id={UiThreadId}, mainForm={(_mainForm != null ? "sí" : "no")}, syncCtx={(UiSyncContext != null ? "sí" : "no")}.");
                if (_mainForm != null)
                {
                    _mainForm.FormClosed += OnMainFormClosed;
                    log.Info($"[Initialize] FormClosed subscribed — form='{_mainForm.Text}' hwnd={_mainForm.Handle}.");
                }
                else
                {
                    log.Warn("[Initialize] No se encontró main form en OpenForms.");
                }
            }
            catch (Exception ex) { log.Warn("[Initialize] FormClosing subscription error: " + ex.Message); }

#if !GX16
            AddCommandTarget(new GxBrainCommandManager(EnsureCoordinator,
                isOpen => SavePanelLayout(null, null, null, null, isOpen),
                (w, h) => SavePanelLayout(w, h, null, null, null),
                (d) => SavePanelLayout(null, null, d, null, null),
                panel => { _currentIePanel = panel; SavePanelLayout(null, null, null, null, true); },
                () => ParseDockLocation(LoadPanelSettings().DockLocation)));
#endif

            // Auto-restore: mostrar panel automáticamente cuando cambia la KB activa
            UIServices.KB.CurrentKBChanged += OnCurrentKBChanged;
            UIServices.KB.KBCreated += OnKBCreated;

            // Race condition: al abrir la KB, el environment activo (rama hija) recién se focaliza
            // cuando dispara CurrentModelChanged. Hasta ese momento WorkingEnvironment apunta al trunk.
            // Por eso el arranque del coordinator se DIFIERE a OnCurrentModelChanged (Opción A).
            UIServices.KB.CurrentModelChanged += OnCurrentModelChanged;

            // Procesar la KB inicial (si ya está cargada al iniciar el plugin)
            OnCurrentKBChanged(UIServices.KB.CurrentKB);

            // KB ya abierta antes de cargar el plugin: el modelo ya está focalizado y CurrentModelChanged
            // no volverá a disparar. Arrancamos una vez con el environment ya resuelto.
            if (UIServices.KB.CurrentKB != null && UIServices.KB.CurrentModel?.Environment?.TargetModel != null)
                OnCurrentModelChanged(null, UIServices.KB.CurrentModel);

            log.Info("GxBrainPackage.Initialize: completado.");
        }

        private void OnKBCreated(Artech.Architecture.Common.Objects.KnowledgeBase kb)
        {
            var log = GxLogger.For<GxBrainPackage>();
            log.Info($"[KBCreated] KB creada/abierta: {kb?.Location}");
            if (kb != null) OnCurrentKBChanged(kb);
        }

        private void OnCurrentKBChanged(Artech.Architecture.Common.Objects.KnowledgeBase kb)
        {
            var log = GxLogger.For<GxBrainPackage>();
            var sw  = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                log.Info($"[KBChanged] T+0ms — kb={(kb?.Location ?? "null")} thread={System.Threading.Thread.CurrentThread.ManagedThreadId}");

                if (kb == null)
                {
                    log.Info("[KBChanged] KB null → ShutdownCoordinator.");
                    log.Info("[KBChanged] CloseWebView retornó — lanzando ShutdownCoordinator en Task.Run.");
                    NLog.LogManager.Flush();

                    System.Threading.Tasks.Task.Run(() => ShutdownCoordinator());
                    return;
                }

                // Panel fue cerrado manualmente? Guardar false para la KB anterior
                if (_panelManuallyClosed && !string.IsNullOrEmpty(_lastKbPath))
                {
                    log.Info($"[KBChanged] T+{sw.ElapsedMilliseconds}ms — panel cerrado manualmente, guardando IsPanelOpen=false para KB anterior.");
                    SavePanelLayout(null, null, null, null, false);
                    _panelManuallyClosed = false;
                }

                _lastKbPath = kb.Location;

                // Opción A: NO arrancamos el coordinator aquí. El environment activo todavía no está
                // focalizado (apunta al trunk). El arranque se difiere a OnCurrentModelChanged, que
                // dispara unos ms después con la rama hija ya resuelta.
                log.Info($"[KBChanged] FIN (UI thread liberado, coordinator diferido a CurrentModelChanged) T+{sw.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                log.Error($"[KBChanged] ERROR T+{sw.ElapsedMilliseconds}ms.", ex);
            }
        }

        // Dispara cuando el IDE focaliza el modelo activo (la rama hija). En este momento —y no antes—
        // el environment activo está resuelto. Aquí arrancamos/reiniciamos el coordinator con la ruta correcta.
        private void OnCurrentModelChanged(KBModel previousModel, KBModel model)
        {
            var log = GxLogger.For<GxBrainPackage>();
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null) return;

                var envPath = ResolveActiveEnvPath(kb, model);
                if (string.IsNullOrWhiteSpace(envPath))
                {
                    log.Info("[ModelChanged] environment aún no resoluble — se ignora.");
                    return;
                }

                // Idempotencia: si ya corre con el mismo environment, no reiniciar.
                if (_coordinator != null && _coordinator.IsRunning && string.Equals(_currentEnvPath, envPath, StringComparison.OrdinalIgnoreCase))
                {
                    log.Info($"[ModelChanged] coordinator ya corriendo para env='{envPath}'.");
                    // Restaurar panel si estaba abierto (ya en UI thread, sin marshal)
                    TryAutoOpenPanelOnUi();
                    return;
                }

                log.Info($"[ModelChanged] env activo resuelto='{envPath}' — (re)iniciando coordinator en background.");
                // Resolver connection string en el hilo UI (UIServices no es thread-safe desde background).
                _lastKbPath = kb.Location;
                var connStr = TryGetKbConnectionString(kb);
                var coordinator = EnsureCoordinator();
                var capturedEnvPath = envPath;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        if (coordinator == null) return;
                        // Esperar a que el motor esté listo (Start() completo, _engineReady seteado).
                        var deadline = System.DateTime.UtcNow.AddMinutes(2);
                        while (!coordinator.IsEngineReady && System.DateTime.UtcNow < deadline)
                            System.Threading.Thread.Sleep(200);
                        if (coordinator.IsEngineReady)
                            TryAutoOpenPanelWithConnStr(connStr, capturedEnvPath, true);
                        else
                            log.Warn("[ModelChanged:BG] coordinator iniciado pero motor no listo tras 2 min — panel no se auto-abre.");
                    }
                    catch (Exception bgEx) { log.Error("[ModelChanged:BG] ERROR.", bgEx); }
                });
            }
            catch (Exception ex) { log.Warn("[ModelChanged] " + ex.Message); }
        }

        // Resuelve la carpeta del environment activo: kb.Location + TargetPath del TargetModel.
        // Usa el modelo focalizado (o CurrentModel) y cae a WorkingEnvironment como respaldo.
        // El nombre/carpeta nunca se hardcodea — sale de TargetPath (Data228, NETSQLServer002, etc.).
        private string ResolveActiveEnvPath(Artech.Architecture.Common.Objects.KnowledgeBase kb, KBModel model = null)
        {
            if (kb == null) return null;
            var m = model ?? UIServices.KB?.CurrentModel;
            var target = m?.Environment?.TargetModel
                      ?? UIServices.KB?.WorkingEnvironment?.TargetModel;
            var targetPath = target?.TargetPath;
            if (string.IsNullOrWhiteSpace(targetPath)) return null;
            return Path.IsPathRooted(targetPath) ? targetPath : Path.Combine(kb.Location, targetPath);
        }

        private void ShutdownCoordinator()
        {
            var log = GxLogger.For<GxBrainPackage>();
            log.Info($"[CLOSE] ShutdownCoordinator START thread={System.Threading.Thread.CurrentThread.ManagedThreadId}");
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _coordinator?.Stop();
                log.Info($"[CLOSE] Stop() T+{sw.ElapsedMilliseconds}ms");
                _coordinator?.Dispose();
                log.Info($"[CLOSE] Dispose() T+{sw.ElapsedMilliseconds}ms");
                _coordinator = null;
                log.Info($"[CLOSE] ShutdownCoordinator FIN T+{sw.ElapsedMilliseconds}ms");
            }
            catch (Exception ex) { log.Warn("[CLOSE] ShutdownCoordinator error: " + ex.Message); }
        }

        private void SavePanelLayout(int? width, int? height, string dock, bool? isPinned, bool? isOpen)
        {
            var log = GxLogger.For<GxBrainPackage>();
            log.Info($"[SavePanelLayout] ENTRY w={width} h={height} dock={dock} pinned={isPinned} open={isOpen} kb={(_lastKbPath ?? "(null)")} env={(_currentEnvPath ?? "(null)")}");
            if (string.IsNullOrEmpty(_lastKbPath))
            {
                log.Warn("[SavePanelLayout] EARLY RETURN: _lastKbPath vacío.");
                return;
            }
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null)
                {
                    log.Warn("[SavePanelLayout] EARLY RETURN: CurrentKB null.");
                    return;
                }
                var connStr = TryGetKbConnectionString(kb);
                if (string.IsNullOrWhiteSpace(connStr))
                {
                    log.Warn("[SavePanelLayout] EARLY RETURN: connStr vacío.");
                    return;
                }
                var repo = new SettingsRepository(connStr);
                var settings = repo.LoadWithEnv(_lastKbPath, _currentEnvPath);
                if (width.HasValue)    settings.PanelWidth  = width.Value;
                if (height.HasValue)   settings.PanelHeight = height.Value;
                if (dock != null)      settings.DockLocation = dock;
                if (isPinned.HasValue) settings.IsPinned    = isPinned.Value;
                if (isOpen.HasValue)   settings.IsPanelOpen = isOpen.Value;
                repo.SaveWithEnv(_lastKbPath, _currentEnvPath, settings);
                log.Info($"[SavePanelLayout] GUARDADO w={settings.PanelWidth} h={settings.PanelHeight} dock={settings.DockLocation} pinned={settings.IsPinned} open={settings.IsPanelOpen}");
            }
            catch (Exception ex)
            {
                log.Warn("[SavePanelLayout] error: " + ex.Message);
            }
        }

        private static ToolWindowDockLocation ParseDockLocation(string dock)
        {
            if (string.IsNullOrEmpty(dock)) return ToolWindowDockLocation.Right;
            switch (dock.ToLowerInvariant())
            {
                case "left":   return ToolWindowDockLocation.Left;
                case "top":    return ToolWindowDockLocation.Top;
                case "bottom": return ToolWindowDockLocation.Bottom;
                default:       return ToolWindowDockLocation.Right;
            }
        }

        private GxBrainSettings LoadPanelSettings()
        {
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null) return new GxBrainSettings();
                var connStr = TryGetKbConnectionString(kb);
                if (string.IsNullOrWhiteSpace(connStr)) return new GxBrainSettings();
                var repo = new SettingsRepository(connStr);
                return repo.LoadWithEnv(_lastKbPath, _currentEnvPath);
            }
            catch (Exception ex)
            {
                GxLogger.For<GxBrainPackage>().Warn("[LoadPanelSettings] " + ex.Message);
                return new GxBrainSettings();
            }
        }

        private GxBrainIePanel CreateAndWireIePanel()
        {
            var iePanel = new GxBrainIePanel();
            iePanel.OnSizeChanged = (w, h) => SavePanelLayout(w, h, null, null, null);
            iePanel.OnDockChanged = (d) => SavePanelLayout(null, null, d, null, null);
            iePanel.OnDisposed = () =>
            {
                SavePanelLayout(null, null, null, null, false);
                _currentIePanel = null;
            };
            _currentIePanel = iePanel;
            var coord = EnsureCoordinator() ?? _coordinator;
            coord?.WireIePanel(iePanel);
            SavePanelLayout(null, null, null, null, true);
            return iePanel;
        }

        public override IToolWindow CreateToolWindow(Guid toolWindowId)
        {
#if !GX16
            if (toolWindowId == GxBrainIePanel.PanelGuid)
            {
                return CreateAndWireIePanel();
            }
#endif

            return base.CreateToolWindow(toolWindowId);
        }

        internal GxBrainCoordinator EnsureCoordinator()
        {
            var log = GxLogger.For<GxBrainPackage>();
            var sw  = System.Diagnostics.Stopwatch.StartNew();
            log.Info($"[EnsureCoord] T+0ms thread={System.Threading.Thread.CurrentThread.ManagedThreadId}");

            var kb = UIServices.KB?.CurrentKB;
            log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — CurrentKB={(kb==null?"null":kb.Location)}");
            if (kb == null) return null;

            // Carpeta del environment activo = kb.Location + TargetPath (sin "web"; lo agregan los consumidores).
            var envPath = ResolveActiveEnvPath(kb);
            log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — envPath='{envPath??"-"}'");

            // Idempotencia por environment: si ya corre con la misma carpeta, reutilizar; si cambió, reiniciar.
            if (_coordinator != null && _coordinator.IsRunning && string.Equals(_currentEnvPath, envPath, StringComparison.OrdinalIgnoreCase))
            {
                log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — coordinator ya corriendo para mismo env, retornando.");
                return _coordinator;
            }

            log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — deteniendo coordinator anterior...");
            _coordinator?.Stop();
            _coordinator?.Dispose();

            try
            {

                if (!string.IsNullOrWhiteSpace(envPath))
                    NLogConfigurator.InitializeForKb(envPath);

                log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — TryGetKbConnectionString...");
                var connStr = TryGetKbConnectionString(kb);
                log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — connStr={(string.IsNullOrEmpty(connStr)?"empty":"ok")}");

                var session  = new SessionContext(kb.Location, connStr, envPath);
                var memory   = !string.IsNullOrWhiteSpace(connStr) ? new MemoryRepository(connStr) : null;

                log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — new GxBrainCoordinator...");
                _coordinator = new GxBrainCoordinator(session, memory);
                _currentEnvPath = envPath;
                _coordinator.WriteMcpPortFile(kb.Location, envPath);
                if (GxBrain.Core.DiagnosticConfig.DisableCoordinatorStart)
                {
                    log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — [DIAG] coordinator.Start() DESHABILITADO por diagnostic.json.");
                }
                else
                {
                    // Start() pesa ~0.5s (registrar 66 tools + escribir configs). Va en segundo plano para
                    // que la ventana del chat abra al instante; el panel muestra "preparando contexto".
                    log.Info($"[EnsureCoord] T+{sw.ElapsedMilliseconds}ms — coordinator.Start() en segundo plano...");
                    var coordToStart = _coordinator;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var swStart = System.Diagnostics.Stopwatch.StartNew();
                            coordToStart.Start();
                            log.Info($"[EnsureCoord] coordinator.Start() FIN en segundo plano (T+{swStart.ElapsedMilliseconds}ms).");
                        }
                        catch (Exception ex) { log.Error("[EnsureCoord] coordinator.Start() en segundo plano falló.", ex); }
                    });
                }

                log.Info($"[EnsureCoord] FIN T+{sw.ElapsedMilliseconds}ms — coordinator listo para KB: {kb.Location}");
            }
            catch (Exception ex)
            {
                log.Error($"[EnsureCoord] ERROR T+{sw.ElapsedMilliseconds}ms.", ex);
                _coordinator = null;
            }

            return _coordinator;
        }

        private void OnMainFormClosed(object sender, System.Windows.Forms.FormClosedEventArgs e)
        {
            var log = GxLogger.For<GxBrainPackage>();
            GxBrainPanel.FormIsClosed = true;
            SavePanelLayout(null, null, null, null, null);
            log.Info("[FormClosed] GeneXus main form cerrado.");
        }

        public override void Close()
        {
            var log = GxLogger.For<GxBrainPackage>();
            if (_mainForm != null)
            {
                try { _mainForm.FormClosed -= OnMainFormClosed; } catch (Exception ex) { log.Warn("[Close] FormClosed: " + ex.Message); }
                _mainForm = null;
            }
            if (_closeFilter != null)
            {
                try { System.Windows.Forms.Application.RemoveMessageFilter(_closeFilter); } catch (Exception ex) { log.Warn("[Close] RemoveMessageFilter: " + ex.Message); }
                _closeFilter = null;
            }
            log.Info("[GxBrainPackage] Close — llamando ShutdownCoordinator.");
            try { UIServices.KB.CurrentKBChanged -= OnCurrentKBChanged; } catch (Exception ex) { log.Warn("[Close] CurrentKBChanged: " + ex.Message); }
            try { UIServices.KB.KBCreated -= OnKBCreated; } catch (Exception ex) { log.Warn("[Close] KBCreated: " + ex.Message); }
            try { UIServices.KB.CurrentModelChanged -= OnCurrentModelChanged; } catch (Exception ex) { log.Warn("[Close] CurrentModelChanged: " + ex.Message); }
            try { ShutdownCoordinator(); } catch (Exception ex) { log.Warn("[Close] ShutdownCoordinator error: " + ex.Message); }
            log.Info("[GxBrainPackage] Close — ANTES de base.Close() (CEF cleanup inminente).");
            NLog.LogManager.Flush();
            base.Close();
        }

        private static string TryGetKbConnectionString(Artech.Architecture.Common.Objects.KnowledgeBase kb)
        {
            var log = GxLogger.For<GxBrainPackage>();
            if (kb == null) return string.Empty;
            try
            {
                // Intento 1 — U14: kb.KBStorage.ConnectionString (tipo concreto en runtime, sin ref en compile time)
                var kbStorage = kb.GetType().GetProperty("KBStorage")?.GetValue(kb);
                if (kbStorage != null)
                {
                    var connStr = kbStorage.GetType().GetProperty("ConnectionString")?.GetValue(kbStorage) as string;
                    if (!string.IsNullOrWhiteSpace(connStr))
                    {
                        log.Info("TryGetKbConnectionString: KBStorage.ConnectionString ok.");
                        return connStr;
                    }
                }

                // Intento 2 — Fallback: kb.ConnectionInfo.ConnectionStringFull
                var connInfo = kb.GetType().GetProperty("ConnectionInfo")?.GetValue(kb);
                if (connInfo != null)
                {
                    var connStr2 = connInfo.GetType().GetProperty("ConnectionStringFull")?.GetValue(connInfo) as string;
                    if (!string.IsNullOrWhiteSpace(connStr2))
                    {
                        log.Info("TryGetKbConnectionString: ConnectionInfo.ConnectionStringFull ok.");
                        return connStr2;
                    }
                }

                log.Warn("TryGetKbConnectionString: KBStorage y ConnectionInfo no disponibles en esta build.");
                return string.Empty;
            }
            catch (Exception ex)
            {
                log.Warn("TryGetKbConnectionString: " + ex.Message);
                return string.Empty;
            }
        }

        // No accede a UIServices — recibe connStr pre-resuelto en hilo UI para ser thread-safe desde background.
        private void TryAutoOpenPanelWithConnStr(string connStr, string envPath, bool forceReset = false)
        {
            if (string.IsNullOrEmpty(_lastKbPath)) return;
            if (string.IsNullOrWhiteSpace(connStr)) return;
            try
            {
                var repo = new SettingsRepository(connStr);
                var settings = repo.LoadWithEnv(_lastKbPath, envPath ?? _currentEnvPath);
                var fr = forceReset;
                var ctx = UiSyncContext;
                if (ctx != null)
                    ctx.Post(_ => TryAutoOpenPanelOnUi(fr), null);
            }
            catch (Exception ex) { GxLogger.For<GxBrainPackage>().Warn("[TryAutoOpenPanelWithConnStr] " + ex.Message); }
        }

        private void TryAutoOpenPanelOnUi(bool forceReset = false)
        {
#if GX16
            // GX16: solo conexión por MCP; el panel no se abre.
            GxLogger.For<GxBrainPackage>().Debug("[TryAutoOpenPanelOnUi] Panel deshabilitado en GeneXus 16.");
#else
            var log = GxLogger.For<GxBrainPackage>();
            log.Info("[TryAutoOpenPanelOnUi] ENTRY forceReset=" + forceReset);
            try
            {
                var panelGuid = GxBrainIePanel.PanelGuid;
                Artech.Architecture.UI.Framework.Controls.IToolWindow existing;
                if (UIServices.ToolWindows.TryGet(panelGuid, out existing))
                {
                    log.Info("[TryAutoOpenPanelOnUi] Panel EXISTE en ToolWindows — mostrando.");
                    UIServices.ToolWindows.ShowToolWindow(panelGuid);
                    if (forceReset)
                    {
                        var iePanel = existing as GxBrainIePanel;
                        if (iePanel != null && _coordinator != null && _coordinator.IsRunning)
                        {
                            log.Info("[TryAutoOpenPanelOnUi] forceReset — enviando resetChat y reconectando panel.");
                            iePanel.SendToJs(new { type = "resetChat" });
                            _coordinator.WireIePanel(iePanel);
                        }
                    }
                    var kb = UIServices.KB?.CurrentKB;
                    if (kb != null)
                    {
                        var connStr = TryGetKbConnectionString(kb);
                        if (!string.IsNullOrWhiteSpace(connStr))
                        {
                            var repo = new SettingsRepository(connStr);
                            var settings = repo.LoadWithEnv(_lastKbPath, _currentEnvPath);
                            log.Info($"[TryAutoOpenPanelOnUi] Settings: open={settings.IsPanelOpen} dock={settings.DockLocation} pinned={settings.IsPinned} w={settings.PanelWidth} h={settings.PanelHeight}");
                            UIServices.ToolWindows.PinToolWindow(panelGuid, settings.IsPinned);
                        }
                    }
                    UIServices.ToolWindows.FocusToolWindow(panelGuid);
                }
                else
                {
                    log.Info("[TryAutoOpenPanelOnUi] Panel NO existe — creando.");
                    var settings = LoadPanelSettings();
                    log.Info($"[TryAutoOpenPanelOnUi] LoadPanelSettings: IsPanelOpen={settings.IsPanelOpen} dock={settings.DockLocation} pinned={settings.IsPinned}");
                    var iePanel = CreateAndWireIePanel();
                    var dockLocation = ParseDockLocation(settings.DockLocation);
                    UIServices.ToolWindows.AddToolWindow(iePanel, dockLocation, true);
                    UIServices.ToolWindows.PinToolWindow(panelGuid, settings.IsPinned);
                    UIServices.ToolWindows.FocusToolWindow(panelGuid);
                    log.Info("[TryAutoOpenPanelOnUi] Panel creado y mostrado.");
                }
            }
            catch (Exception ex) { log.Warn("[TryAutoOpenPanelOnUi] " + ex.Message); }
#endif
        }

        private static void SetIeEmulationMode()
        {
            try
            {
                var appName = System.IO.Path.GetFileName(
                    System.Windows.Forms.Application.ExecutablePath);
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION"))
                {
                    key.SetValue(appName, 11001, Microsoft.Win32.RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { GxLogger.For<GxBrainPackage>().Warn("[SetIeEmulationMode] " + ex.Message); }
        }

    }
}