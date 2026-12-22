using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;

namespace GxBrain.Nexus.Plugin
{
    // Login obligatorio: qué trabajo se detiene al cerrarse la sesión de GitHub y qué se reanuda al iniciarla.
    // Libres del login (decisión del usuario): chequeo de modelos gratis, avisos de GitHub y lectura periódica
    // de la KB para el contexto.
    public partial class GxBrainCoordinator
    {
        // 1 = el último estado visto tenía sesión. Sirve para actuar solo en las transiciones.
        private int _sessionActive;

        private bool IsSessionAllowed() => LoginGuard.IsAllowed(_login);

        private void OnLoginStateChanged(LoginSnapshot snapshot)
        {
            PushLoginState();
            var active = snapshot != null && snapshot.State == LoginState.LoggedIn ? 1 : 0;
            if (Interlocked.Exchange(ref _sessionActive, active) == active) return;
            if (active == 1) Task.Run(() => ResumeSessionWork());
            else StopSessionWork();
        }

        private void ResumeSessionWork()
        {
            try
            {
                // Antes de que Start() termine no hay nada que reanudar: Start() lo hace al final.
                if (!IsRunning || !IsSessionAllowed()) return;
                Log.Info("[Login] Sesión iniciada: se reanuda el trabajo de GxBrain.");
                EnsureSettings();
                InitializeSessionData();
                var panel = _iePanel;
                if (panel != null && panel.IsReady) panel.OnPanelReady?.Invoke();
            }
            catch (Exception ex) { Log.Warn("[Login] ResumeSessionWork: " + ex.Message); }
        }

        // Cada paso es independiente: la falla de uno no puede dejar los demás corriendo.
        private void StopSessionWork()
        {
            Log.Warn("[Login] Sesión cerrada: se detiene todo el trabajo en curso.");
            SafeStopStep("agentes", RevokeAgentRuns);
            SafeStopStep("fases", () =>
            {
                if (_phaseOrch != null && _phaseOrch.IsActive)
                {
                    _phaseOrch.Abort();
                    Log.Warn("[Login] Plan de fases abortado. Las fases ya aplicadas permanecen (sin reversión automática).");
                }
            });
            SafeStopStep("llamadas al modelo", () =>
            {
                _llmClient?.CancelAllRuns();
                _agentLlmClient?.CancelAllRuns();
                _sentinelLlmClient?.CancelAllRuns();
                _agentServePool?.CancelAllRuns();
            });
            // Stop() espera la salida del proceso: fuera del hilo que cerró la sesión.
            Task.Run(() =>
            {
                SafeStopStep("serve chat", () => { if (!_freeCheckRunning) _serveRunner?.Stop(); });
                SafeStopStep("serve agentes", () => _agentServeRunner?.Stop());
                SafeStopStep("serve sentinel", () => _sentinelServeRunner?.Stop());
                SafeStopStep("serve pool", () => _agentServePool?.StopAll());
            });
        }

        private void RevokeAgentRuns()
        {
            foreach (var h in _agentRunHandles.Values.ToArray())
            {
                if (h?.Context == null) continue;
                h.Context.Revoke();
                h.Client?.CancelRun(h.CurrentSessionId);
                DiscardPendingBatchForObject(h.Context.ObjectType, h.Context.ObjectName);
                Log.Warn($"[Login] Agente '{h.Context.AgentName}' cancelado sobre {h.Context.ObjectType}:{h.Context.ObjectName}.");
            }
            lock (_agentStateLock) { _agentsAwaitingObjectUnlock.Clear(); }
        }

        private void SafeStopStep(string name, Action step)
        {
            try { step(); }
            catch (Exception ex) { Log.Warn($"[Login] No se pudo detener ({name}): {ex.Message}"); }
        }
    }
}
