using System;
using System.Drawing;
using System.Windows.Forms;
using Artech.Architecture.UI.Framework.Controls;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    public class GxToolTesterWindow : IToolWindow
    {
        public static readonly Guid WindowGuid = new Guid("C3D5E7F9-2B4A-4D6E-9F1B-3C5D7E9F1B3A");

        private static readonly GxLogger Log = GxLogger.For<GxToolTesterWindow>();

        private readonly string _kbPath;
        private readonly string _connectionString;
        private readonly string _environmentPath;
        private GxToolTesterPanel _panel;

        public GxToolTesterWindow(string kbPath, string connectionString, string environmentPath)
        {
            _kbPath            = kbPath;
            _connectionString  = connectionString;
            _environmentPath   = environmentPath;
        }

        // ── IToolWindow ───────────────────────────────────────────────────────

        public Guid Id => WindowGuid;
        public string ToolName { get => "GxBrain Tool Tester"; set { } }
        public Icon Icon => null;
        public Bitmap Bitmap => null;
        public Shortcut Shortcut => Shortcut.None;
        public bool ShowInViewMenu => true;

        public Control Control
        {
            get
            {
                if (_panel == null)
                {
                    _panel = new GxToolTesterPanel { Dock = DockStyle.Fill };
                    _panel.HandleCreated += OnPanelHandleCreated;
                }
                return _panel;
            }
        }

        public void OnToolWindowTabClicked() { }
        public void Reset() { }

        private void OnPanelHandleCreated(object sender, EventArgs e)
        {
            try
            {
                // Re-fetch KB en el momento de creación del panel por si CreateToolWindow
                // fue llamado antes de que hubiera KB activa (caso: restore de layout).
                var kb = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB;

                var kbPath = !string.IsNullOrEmpty(_kbPath)
                    ? _kbPath
                    : (kb?.Location ?? string.Empty);

                var connStr = _connectionString;

                string envPath = _environmentPath;
                if (string.IsNullOrEmpty(envPath) && kb != null)
                {
                    var activeEnv = kb.DesignModel?.Environment?.TargetModel;
                    var envName   = activeEnv?.TargetPath;
                    if (!string.IsNullOrEmpty(envName))
                        envPath = System.IO.Path.Combine(kb.Location, envName);
                }

                _panel.Initialize(kbPath, connStr, envPath);
            }
            catch (Exception ex)
            {
                Log.Error("Error al inicializar GxToolTesterPanel.", ex);
            }
        }
    }
}
