using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using GxBrain.Core.Tones;
using GxBrain.Core.Validation;
using GxBrain.Nexus.Plugin.Mcp.Settings;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Configuración por terminal (GET/POST /settings del servidor MCP, que usa GxBrain.Connect). Lee y cambia
    /// solo lectura, tono y log por el mismo método que el panel (HandleSaveSettings). Modelo, esfuerzo e idioma
    /// los maneja el cliente de la terminal; lo del chat interno se cambia en el panel.
    /// Desactivar el modo solo lectura pide confirmación en un diálogo de GeneXus: sin eso, cualquier proceso
    /// local (una IA con terminal incluida) podría quitar el freno de escritura.
    /// </summary>
    public partial class GxBrainCoordinator
    {
        private static readonly TimeSpan ReadOnlyConfirmTimeout = TimeSpan.FromMinutes(2);
        private readonly ReadOnlyConfirmationSlot _readOnlyConfirmSlot = new ReadOnlyConfirmationSlot();

        private ITerminalSettingsHandler CreateTerminalSettingsHandler() => new TerminalSettingsAdapter(this);

        private sealed class TerminalSettingsAdapter : ITerminalSettingsHandler
        {
            private readonly GxBrainCoordinator _c;
            public TerminalSettingsAdapter(GxBrainCoordinator c) { _c = c; }
            public TerminalSettingsResponse GetSettings() => _c.GetSettingsForTerminal();
            public TerminalSettingsResponse UpdateSettings(JObject changes) => _c.UpdateSettingsFromTerminal(changes);
        }

        private TerminalSettingsResponse GetSettingsForTerminal()
        {
            EnsureSettings();
            bool loggedIn = LoginGuard.IsAllowed(_login);
            var snap = _login?.Current;
            return TerminalSettingsResponse.Ok(new
            {
                kb = _session?.KbPath,
                environment = _session?.EnvironmentPath,
                login = new { loggedIn, user = loggedIn ? snap?.Login : null },
                settings = CurrentTerminalSettings(),
                toneReminder = ToneReminder.For(_toneId, _language),   // null con el tono default
                options = new
                {
                    tones = ToneLibrary.All.Select(t => new { id = t.Id, name = t.DisplayName }).ToList()
                }
            });
        }

        private JObject CurrentTerminalSettings() => new JObject
        {
            [TerminalSettingsValidator.ReadOnly]            = _readonlySwitch.Requested,
            [TerminalSettingsValidator.Tone]                = _toneId,
            [TerminalSettingsValidator.EnableLogging]       = _gxSettings?.EnableLogging ?? false
        };

        private TerminalSettingsResponse UpdateSettingsFromTerminal(JObject changes)
        {
            EnsureSettings();
            var normalized = TerminalSettingsValidator.Normalize(changes, ToneLibrary.All.Select(t => t.Id), out var error,
                ToneLibrary.All.ToDictionary(t => t.Id, t => t.DisplayName));
            if (normalized == null) return TerminalSettingsResponse.Error(400, error);

            var ro = normalized[TerminalSettingsValidator.ReadOnly];
            if (ro != null && !(bool)ro && _readonlySwitch.Requested)
            {
                var confirmation = new ReadOnlyConfirmation(ReadOnlyConfirmTimeout);
                if (!_readOnlyConfirmSlot.TryOpen(confirmation))
                {
                    Log.Warn("[Settings] Desactivar solo lectura por terminal: ya hay una confirmación pendiente.");
                    return TerminalSettingsResponse.Error(403,
                        "Ya hay una confirmación pendiente en GeneXus: respóndela allí. El modo solo lectura sigue activado.");
                }
                bool? answer;
                try { answer = ConfirmDisableReadOnly(confirmation); }
                finally { _readOnlyConfirmSlot.Release(confirmation); }
                if (answer != true)
                {
                    Log.Warn("[Settings] Desactivar solo lectura por terminal: " + (answer == false ? "rechazado en GeneXus." : "sin respuesta en GeneXus."));
                    return TerminalSettingsResponse.Error(403, answer == false
                        ? "Rechazado en GeneXus: el modo solo lectura sigue activado."
                        : "No se confirmó en GeneXus a tiempo (2 minutos): el modo solo lectura sigue activado.");
                }
            }

            Log.Info("[Settings] Cambio por terminal: " + normalized.ToString(Newtonsoft.Json.Formatting.None));
            HandleSaveSettings(normalized.ToString(Newtonsoft.Json.Formatting.None));
            RefreshPanelSettings();
            return TerminalSettingsResponse.Ok(new
            {
                saved = true,
                // Solo lectura pedido con una escritura u validación en curso: entra en vigor al terminar.
                readOnlyPending = _readonlySwitch.IsPending,
                readOnlyNote = _readonlySwitch.IsPending ? Mcp.Execution.ReadOnlyTexts.ActivationDeferred(_language) : null,
                settings = CurrentTerminalSettings(),
                toneReminder = ToneReminder.For(_toneId, _language)
            });
        }

        /// <summary>
        /// Diálogo Sí/No en GeneXus. true = aceptado, false = rechazado, null = sin respuesta o sin ventana.
        /// </summary>
        private bool? ConfirmDisableReadOnly(ReadOnlyConfirmation confirmation)
        {
            var form = FindLiveUiForm();
            if (form == null)
            {
                Log.Warn("[Settings] No hay ventana de GeneXus para confirmar: no se desactiva solo lectura.");
                return null;
            }

            DispatchToUi(null, () =>
            {
                try
                {
                    if (confirmation.Remaining == TimeSpan.Zero) return;   // venció antes de poder mostrarse
                    using (var dialog = new ReadOnlyConfirmDialog(confirmation, "GxBrain — Configuración",
                        "Una terminal pide DESACTIVAR el modo solo lectura de GxBrain.\n\n" +
                        "GxBrain podrá aplicar cambios en la KB (cada plan sigue necesitando tu aprobación).\n\n" +
                        "¿Desactivar el modo solo lectura?"))
                    {
                        // Con GeneXus minimizado, una ventana hija quedaría oculta: se muestra sin dueño.
                        if (form.WindowState == FormWindowState.Minimized) dialog.ShowDialog();
                        else
                        {
                            dialog.StartPosition = FormStartPosition.CenterParent;
                            dialog.ShowDialog(form);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("[Settings] Diálogo de confirmación falló.", ex);
                    confirmation.Abandon();
                }
            });

            return confirmation.Wait();
        }

        // GX18: si el panel está abierto, que muestre los valores nuevos.
        private void RefreshPanelSettings()
        {
            var panel = _iePanel;
            if (panel == null) return;
            DispatchToUi(null, () =>
            {
                try { panel.SendToJs(new { type = "initSettings", settings = BuildSettingsJson() }); }
                catch (Exception ex) { Log.Warn("[Settings] No se pudo refrescar el panel: " + ex.Message); }
            });
        }
    }
}
