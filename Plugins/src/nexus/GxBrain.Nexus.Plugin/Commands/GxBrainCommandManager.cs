using System;
using System.Windows.Forms;
using Artech.Architecture.UI.Framework.Helper;
using Artech.Architecture.UI.Framework.Services;
using Artech.Common.Framework.Commands;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;

namespace GxBrain.Nexus.Plugin.Commands
{
    internal class GxBrainCommandManager : CommandDelegator
    {
        private static readonly GxLogger Log = GxLogger.For<GxBrainCommandManager>();

        private readonly Func<GxBrainCoordinator> _getCoordinator;
        private readonly Action<bool> _onPanelOpenChanged;
        private readonly Action<int, int> _onPanelSizeChanged;
        private readonly Action<string> _onPanelDockChanged;
        private readonly Action<GxBrainIePanel> _onPanelCreated;
        private readonly Func<ToolWindowDockLocation> _getSavedDockLocation;

        internal GxBrainCommandManager(Func<GxBrainCoordinator> getCoordinator = null, Action<bool> onPanelOpenChanged = null, Action<int, int> onPanelSizeChanged = null, Action<string> onPanelDockChanged = null, Action<GxBrainIePanel> onPanelCreated = null, Func<ToolWindowDockLocation> getSavedDockLocation = null)
        {
            _getCoordinator = getCoordinator;
            _onPanelOpenChanged = onPanelOpenChanged;
            _onPanelSizeChanged = onPanelSizeChanged;
            _onPanelDockChanged = onPanelDockChanged;
            _onPanelCreated = onPanelCreated;
            _getSavedDockLocation = getSavedDockLocation;
            AddCommand(GxBrainCommandKeys.OpenIeChat,    new ExecHandler(ExecOpenIeChat));
        }

        // ── GxBrain IE Chat ───────────────────────────────────────────────────

        private bool ExecOpenIeChat(CommandData commandData)
        {
            var kb = UIServices.KB?.CurrentKB;
            if (kb == null)
            {
                MessageBox.Show("Abrir una Knowledge Base primero.", "GxBrain IE",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            try
            {
                var coordinator = _getCoordinator?.Invoke();
                if (coordinator == null)
                {
                    MessageBox.Show("No se pudo inicializar GxBrain.", "GxBrain IE",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                var panelGuid = GxBrainIePanel.PanelGuid;
                Artech.Architecture.UI.Framework.Controls.IToolWindow existing;
                bool found = UIServices.ToolWindows.TryGet(panelGuid, out existing);

                if (!found)
                {
                    var iePanel = new GxBrainIePanel();
                    iePanel.OnSizeChanged = (w, h) => _onPanelSizeChanged?.Invoke(w, h);
                    iePanel.OnDockChanged = (d) => _onPanelDockChanged?.Invoke(d);
                    iePanel.OnDisposed = () => _onPanelOpenChanged?.Invoke(false);
                    coordinator.WireIePanel(iePanel);
                    var dockLocation = _getSavedDockLocation?.Invoke() ?? ToolWindowDockLocation.Right;
                    UIServices.ToolWindows.AddToolWindow(iePanel, dockLocation, true);
                    _onPanelCreated?.Invoke(iePanel);
                }
                else
                {
                    var iePanel = existing as GxBrainIePanel;
                    if (iePanel != null)
                    {
                        iePanel.OnSizeChanged = (w, h) => _onPanelSizeChanged?.Invoke(w, h);
                        iePanel.OnDockChanged = (d) => _onPanelDockChanged?.Invoke(d);
                        iePanel.OnDisposed = () => _onPanelOpenChanged?.Invoke(false);
                        coordinator.WireIePanel(iePanel);
                        _onPanelCreated?.Invoke(iePanel);
                    }
                }
                UIServices.ToolWindows.FocusToolWindow(panelGuid);
                Log.Info("[IeChat] Antes de _onPanelOpenChanged(true).");
                _onPanelOpenChanged?.Invoke(true);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("[IeChat] " + ex.Message, ex);
                return false;
            }
        }
    }
}
