using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Artech.Architecture.UI.Framework.Controls;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.Win32;

namespace GxBrain.Nexus.Panel
{
    internal class IeBrowserEx : WebBrowser
    {
        private readonly GxBrainIePanel _panel;

        public IeBrowserEx(GxBrainIePanel panel) { _panel = panel; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V))
            {
                _panel.HandlePaste();
                return true;
            }
            if (keyData == (Keys.Control | Keys.C))
            {
                _panel.HandleCopy();
                return true;
            }
            if (keyData == (Keys.Control | Keys.X))
            {
                _panel.HandleCut();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    public class GxBrainIePanel : IToolWindow, IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<GxBrainIePanel>();

        public static readonly Guid PanelGuid = new Guid("B4E8D2F1-3C6A-4D9E-8F1B-5A7C9E2D4F6B");

        private IeBrowserEx _browser;
        private System.Windows.Forms.Panel _container;
        private bool _disposing;
        private bool _gotHtmlReady;
        private bool _docCompleted;
        private bool _onPanelFired;
        private Queue<object> _pendingMessages = new Queue<object>();
        private System.Windows.Forms.Timer _resizeDebounce;
        private int _lastWidth;
        private int _lastHeight;
        private string _lastDock;

        public bool IsReady => _gotHtmlReady && _docCompleted;

        public GxBrainIeHostObject HostObject { get; } = new GxBrainIeHostObject();

        public Action<string> OnProcessMessage { get; set; }
        public Action OnPanelReady { get; set; }
        public Func<string> GetWorkDir { get; set; }
        /// <summary>Opcional: devuelve el arreglo JSON de modelos cacheado por el coordinador.</summary>
        public Func<string> GetModelsJson { get; set; }
        public Action<int, int> OnSizeChanged { get; set; }
        public Action<string> OnDockChanged { get; set; }
        public Action OnDisposed { get; set; }

        public static GxBrainIePanel Pending { get; set; }

        public GxBrainIePanel()
        {
            Pending = this;
            HostObject.OnProcessMessage = (json) =>
            {
                Log.Info("[IePanel] HostObject.OnProcessMessage json=" + (json != null && json.Length > 120 ? json.Substring(0, 120) + "..." : json ?? "null"));
                try
                {
                    var msg = JObject.Parse(json);
                    var type = (string)msg["type"];
                    Log.Info("[IePanel] HostObject.OnProcessMessage parsed type=" + (type ?? "null"));
                    if (type == "htmlReady")
                    {
                        _gotHtmlReady = true;
                        Log.Info("[IePanel] htmlReady recibido. _gotHtmlReady=true _docCompleted=" + _docCompleted + " _onPanelFired=" + _onPanelFired);
                        TryFireReady();
                        return;
                    }
                    OnProcessMessage?.Invoke(json);
                }
                catch (Exception ex) { Log.Warn("[IePanel] OnProcessMessage exception: " + ex.Message); }
            };
        }

        // ── IToolWindow ───────────────────────────────────────────────────────

        private static Icon _cachedIcon;
        private static Bitmap _cachedBitmap;

        public Guid Id => PanelGuid;
        public string ToolName { get => "GxBrain IA"; set { } }
        public Icon Icon => _cachedIcon ?? (_cachedIcon = GxBrainPanel.BuildPanelIcon());
        public Bitmap Bitmap => _cachedBitmap ?? (_cachedBitmap = GxBrainPanel.BuildPanelBitmap());
        public Shortcut Shortcut => Shortcut.None;
        public bool ShowInViewMenu => true;

        public Control Control
        {
            get
            {
                if (_container == null)
                {
                    Log.Info("[IePanel] Control creado, version=" + Assembly.GetExecutingAssembly().GetName().Version);
                    _container = new System.Windows.Forms.Panel
                    {
                        Dock = DockStyle.Fill,
                        MinimumSize = new Size(220, 300),
                        BackColor = Color.FromArgb(30, 30, 46)
                    };

                    _container.Resize += OnContainerResize;
                    _container.ParentChanged += OnContainerParentChanged;

                    _resizeDebounce = new System.Windows.Forms.Timer { Interval = 500 };
                    _resizeDebounce.Tick += (s, e) =>
                    {
                        _resizeDebounce.Stop();
                        if (_container == null) return;
                        var w = _container.Width;
                        var h = _container.Height;
                        if (w > 0 && h > 0 && (w != _lastWidth || h != _lastHeight))
                        {
                            _lastWidth = w;
                            _lastHeight = h;
                            OnSizeChanged?.Invoke(w, h);
                        }
                    };

                    _browser = new IeBrowserEx(this)
                    {
                        Dock = DockStyle.Fill,
                        ScriptErrorsSuppressed = true,
                        ScrollBarsEnabled = false,
                        IsWebBrowserContextMenuEnabled = true,
                        ObjectForScripting = HostObject
                    };

                    _browser.DocumentCompleted += (s, e) =>
                    {
                        Log.Info("[IePanel] DocumentCompleted.");
                        _docCompleted = true;
                        if (!_gotHtmlReady)
                        {
                            Log.Warn("[IePanel] htmlReady no recibido — forzando flag por DocumentCompleted.");
                            _gotHtmlReady = true;
                        }
                        TryFireReady();
                    };

                    var workDir = GetWorkDir?.Invoke() ?? string.Empty;
                    Log.Info("[IePanel] DBG-1 GetWorkDir=" + (GetWorkDir != null ? "set" : "NULL") + " workDir='" + (workDir ?? "") + "'");
                    Log.Info("[IePanel] DBG-2 ObjectForScripting=" + (HostObject != null ? "OK" : "NULL"));
                    // Sin coordinador conectado no se lanza opencode: la lista llega luego por initModels (exige sesión de GitHub).
                    var modelsJson = GetModelsJson?.Invoke() ?? "[]";
                    Log.Info("[IePanel] DBG-3 modelsJson length=" + (modelsJson?.Length ?? 0));
                    var html = IeChatHtmlBuilder.Build(modelsJson,
                        Assembly.GetExecutingAssembly().GetName().Version.ToString());
                    Log.Info("[IePanel] DBG-4 DocumentText asignando " + (html?.Length ?? 0) + " bytes");
                    // TEMP: extraer JS para generar fuente permanente
                    try {
                        var jsStart = html.IndexOf("<script>") + 8;
                        var jsEnd = html.IndexOf("</script>");
                        var js = html.Substring(jsStart, jsEnd - jsStart);
                        var srcDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(IeChatHtmlBuilder).Assembly.Location), "Chat");
                        System.IO.Directory.CreateDirectory(srcDir);
                        System.IO.File.WriteAllText(System.IO.Path.Combine(srcDir, "gxbrain_chat.js"), js);
                        Log.Info("[IePanel] DBG-JS salvado a Chat/gxbrain_chat.js (" + js.Length + " bytes)");
                    } catch (Exception exJs) { Log.Warn("[IePanel] DBG-JS error: " + exJs.Message); }
                    _browser.DocumentText = html;

                    _container.HandleCreated += (sender, args) =>
                    {
                        Log.Info("[IePanel] HandleCreated — calling TryFireReady _gotHtmlReady=" + _gotHtmlReady + " _docCompleted=" + _docCompleted + " pending=" + _pendingMessages.Count);
                        TryFireReady();
                    };
                    _container.Controls.Add(_browser);
                    Log.Info("[IePanel] _container.Parent=" + (_container.Parent?.GetType().FullName ?? "null"));
                    _container.ParentChanged += (s2, e2) =>
                    {
                        Log.Info("[IePanel] ParentChanged → " + (_container.Parent?.GetType().FullName ?? "null"));
                    };
                }
                return _container;
            }
        }

        public void OnToolWindowTabClicked() { }
        public void Reset() { }

        // ── C# → JS bridge ───────────────────────────────────────────────────

        internal void HandlePaste()
        {
            try
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrEmpty(text))
                    _browser?.Document?.InvokeScript("gxPaste", new object[] { text });
            }
            catch (Exception ex) { Log.Warn("[IePanel] HandlePaste: " + ex.Message); }
        }

        internal void HandleCopy()
        {
            try
            {
                var sel = _browser?.Document?.InvokeScript("gxGetSel") as string;
                if (!string.IsNullOrEmpty(sel))
                    Clipboard.SetText(sel);
            }
            catch (Exception ex) { Log.Warn("[IePanel] HandleCopy: " + ex.Message); }
        }

        internal void HandleCut()
        {
            try
            {
                var sel = _browser?.Document?.InvokeScript("gxCut") as string;
                if (!string.IsNullOrEmpty(sel))
                    Clipboard.SetText(sel);
            }
            catch (Exception ex) { Log.Warn("[IePanel] HandleCut: " + ex.Message); }
        }

        public void SendToJs(object data)
        {
            if (_container != null && _container.IsHandleCreated && _container.InvokeRequired)
            {
                _container.BeginInvoke(new Action(() => SendToJs(data)));
                return;
            }
            if (_browser?.Document != null && _gotHtmlReady && _docCompleted)
            {
                var json = JsonConvert.SerializeObject(data);
                var type = ExtractType(data);
                Log.Info("[IePanel] SendToJs direct type=" + type + " thread=" + System.Threading.Thread.CurrentThread.ManagedThreadId);
                try { _browser.Document.InvokeScript("gxOnHostMessage", new object[] { json }); Log.Info("[IePanel] InvokeScript OK: " + type); }
                catch (Exception ex) { Log.Warn("[IePanel] InvokeScript FAIL: " + ex.Message); }
                UpdateDomDirect(data, type);
            }
            else
            {
                var t = ExtractType(data);
                Log.Warn("[IePanel] SendToJs encolando (gotHtml=" + _gotHtmlReady + " docCpl=" + _docCompleted + ") type=" + t + " pending=" + _pendingMessages.Count + " thread=" + System.Threading.Thread.CurrentThread.ManagedThreadId);
                _pendingMessages.Enqueue(data);
                TryFireReady();
            }
        }

        private static string ExtractType(object data)
        {
            try
            {
                if (data == null) return "null";
                var jobj = data as Newtonsoft.Json.Linq.JObject;
                if (jobj != null) return (string)jobj["type"] ?? "?";
                var props = data.GetType().GetProperties();
                foreach (var p in props)
                {
                    if (string.Equals(p.Name, "type", System.StringComparison.OrdinalIgnoreCase))
                    {
                        var val = p.GetValue(data);
                        return val?.ToString() ?? "?";
                    }
                }
            }
            catch (System.Exception ex) { Log.Warn("[IePanel] No se pudo leer el tipo del mensaje: " + ex.Message); }
            return "?";
        }

        /// <summary>Vacía la cola de mensajes pendientes hacia el JS.</summary>
        public void FlushPending()
        {
            if (_browser?.Document == null) return;
            while (_pendingMessages.Count > 0) FlushOne();
        }

        private void FlushOne()
        {
            if (_browser?.Document == null) return;
            var data = _pendingMessages.Dequeue();
            var json = JsonConvert.SerializeObject(data);
            Log.Info("[IePanel] FlushOne " + (json != null && json.Length > 120 ? json.Substring(0, 120) + "..." : json ?? "null"));
            try { _browser.Document.InvokeScript("gxOnHostMessage", new object[] { json }); Log.Info("[IePanel] Flush InvokeScript OK"); }
            catch (Exception ex) { Log.Warn("[IePanel] Flush InvokeScript FAIL: " + ex.Message); }
        }

        private void TryFireReady()
        {
            Log.Info("[IePanel] DBG-TRY gotHtml=" + _gotHtmlReady + " docCpl=" + _docCompleted + " fired=" + _onPanelFired + " OnPanelReady=" + (OnPanelReady != null ? "set" : "NULL") + " pending=" + _pendingMessages.Count + " thread=" + System.Threading.Thread.CurrentThread.ManagedThreadId);
            if (!_gotHtmlReady || !_docCompleted || _onPanelFired) return;
            if (OnPanelReady == null) return;
            _onPanelFired = true;
            Log.Info("[IePanel] Flushing " + _pendingMessages.Count + " mensajes pendientes.");
            while (_pendingMessages.Count > 0) FlushOne();
            OnPanelReady?.Invoke();
            ForceButtonReady();
        }

        /// <summary>Actualiza el DOM directamente para mensajes críticos (bypass InvokeScript).</summary>
        private void UpdateDomDirect(object data, string type)
        {
            try
            {
                if (_browser?.Document == null) return;
                if (type == "contextProgress")
                {
                    var jobj = data as Newtonsoft.Json.Linq.JObject;
                    if (jobj == null) return;
                    var detail = (string)jobj["detail"] ?? "";
                    var done = (bool)(jobj["done"] ?? false);
                    var news = _browser.Document.GetElementById("ctxNews");
                    if (news != null) news.InnerText = detail;
                    if (done)
                    {
                        var btn = _browser.Document.GetElementById("startChatBtn");
                        if (btn != null)
                        {
                            btn.SetAttribute("class", "ready");
                            Log.Info("[IePanel] UpdateDomDirect contextProgress DONE class=ready.");
                        }
                        Log.Info("[IePanel] UpdateDomDirect contextProgress DONE btn actualizado.");
                    }
                }
                else if (type == "resetChat")
                {
                    var btn = _browser.Document.GetElementById("startChatBtn");
                    if (btn != null) { btn.SetAttribute("class", ""); btn.InnerText = "Generando contexto…"; }
                    var news = _browser.Document.GetElementById("ctxNews");
                    if (news != null) news.InnerText = "Preparando el contexto de la KB…";
                }
            }
            catch (Exception ex) { Log.Warn("[IePanel] UpdateDomDirect error: " + ex.Message); }
        }

        /// <summary>Safety net: fuerza botón vía DOM directo (sin InvokeScript).</summary>
        private void ForceButtonReady()
        {
            try
            {
                if (_browser?.Document == null) return;
                var btn = _browser.Document.GetElementById("startChatBtn");
                if (btn != null)
                {
                    btn.SetAttribute("class", "ready");
                    Log.Info("[IePanel] ForceButtonReady: btn class=ready OK.");
                }
                else Log.Warn("[IePanel] ForceButtonReady: btn no encontrado en DOM.");
            }
            catch (Exception ex) { Log.Warn("[IePanel] ForceButtonReady error: " + ex.Message); }
        }

        private void OnContainerResize(object sender, EventArgs e)
        {
            if (_resizeDebounce == null) return;
            _resizeDebounce.Stop();
            _resizeDebounce.Start();
        }

        private void OnContainerParentChanged(object sender, EventArgs e)
        {
            var dock = DetectDockLocation();
            if (dock != null && dock != _lastDock)
            {
                _lastDock = dock;
                OnDockChanged?.Invoke(dock);
            }

            var parent = _container?.Parent;
            if (parent != null)
            {
                var typeName = parent.GetType().FullName;
                if (typeName != null && typeName.Contains("UltraWinDock") && _container.IsHandleCreated)
                {
                    _container.BeginInvoke(new Action(() =>
                    {
                        var redock = DetectDockLocation();
                        if (redock != null && redock != _lastDock)
                        {
                            _lastDock = redock;
                            OnDockChanged?.Invoke(redock);
                        }
                    }));
                }
            }
        }

        private string DetectDockLocation()
        {
            try
            {
                var parent = _container?.Parent;
                if (parent == null) return "Right";

                var typeName = parent.GetType().FullName;
                if (typeName != null && typeName.Contains("UltraWinDock"))
                {
                    var dockAreaPaneProp = parent.GetType().GetProperty("DockAreaPane",
                        BindingFlags.Public | BindingFlags.Instance);
                    if (dockAreaPaneProp != null)
                    {
                        var pane = dockAreaPaneProp.GetValue(parent);
                        if (pane != null)
                        {
                            var dockedLocProp = pane.GetType().GetProperty("DockedLocation",
                                BindingFlags.Public | BindingFlags.Instance);
                            if (dockedLocProp != null)
                            {
                                var loc = dockedLocProp.GetValue(pane)?.ToString() ?? "";
                                Log.Info("[IePanel] DetectDockLocation via DockAreaPane.DockedLocation=" + loc);
                                if (loc.Contains("Left"))   return "Left";
                                if (loc.Contains("Right"))  return "Right";
                                if (loc.Contains("Top"))    return "Top";
                                if (loc.Contains("Bottom")) return "Bottom";
                            }
                        }
                    }
                }

                var dockProp = _container?.Parent?.GetType()
                    .GetProperty("Dock", BindingFlags.Public | BindingFlags.Instance);
                if (dockProp != null)
                {
                    var dockVal = dockProp.GetValue(_container?.Parent)?.ToString();
                    Log.Info("[IePanel] DetectDockLocation fallback Control.Dock=" + (dockVal ?? "null"));
                    if (dockVal == "Left" || dockVal == "Right" || dockVal == "Top" || dockVal == "Bottom")
                        return dockVal;
                }
                return "Right";
            }
            catch (Exception ex)
            {
                Log.Warn("[IePanel] DetectDockLocation error: " + ex.Message);
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposing) return;
            Cleanup();
            OnDisposed?.Invoke();
        }

        public void Cleanup()
        {
            if (_disposing) return;
            _disposing = true;
            try { _resizeDebounce?.Stop(); _resizeDebounce?.Dispose(); } catch (System.Exception ex) { Log.Warn("[IePanel] Cleanup timer: " + ex.Message); }
            _resizeDebounce = null;
            try { _browser?.Dispose(); } catch (System.Exception ex) { Log.Warn("[IePanel] Cleanup browser: " + ex.Message); }
            _browser = null;
            _container = null;
        }
    }
}
