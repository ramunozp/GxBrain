using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // ── Comando de chat /agent list|on|off <índice> ────────────────────────

        // true SOLO si el agente fue habilitado explícitamente con /agent on (default: apagado —
        // pedido explícito del usuario, 2026-07-21: un agente nuevo nunca debe dispararse solo por
        // existir el archivo .md, hace falta que alguien lo prenda a mano). Se consulta en CADA
        // disparo (TriggerAgents), no solo al listar.
        private bool IsAgentEnabled(string agentName)
        {
            if (_settingsSvc == null || _session == null) return false;
            try
            {
                var val = _settingsSvc.ReadStatWithEnv(_session.KbPath, _session.EnvironmentPath, "agent_enabled:" + agentName);
                return val == "true";
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] IsAgentEnabled('{agentName}'): {ex.Message}"); return false; }
        }

        private void SetAgentEnabled(string agentName, bool enabled)
        {
            if (_settingsSvc == null || _session == null) return;
            try
            {
                _settingsSvc.SaveStatWithEnv(_session.KbPath, _session.EnvironmentPath,
                    "agent_enabled:" + agentName, enabled ? "true" : "false");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] SetAgentEnabled('{agentName}', {enabled}): {ex.Message}"); }
        }

        private const string AgentEnabledKeyPrefix = "agent_enabled:";

        private void ForgetAgentEnabledState(string agentName)
        {
            if (_settingsSvc == null || _session == null || string.IsNullOrEmpty(agentName)) return;
            try
            {
                _settingsSvc.DeleteStatWithEnv(_session.KbPath, _session.EnvironmentPath, AgentEnabledKeyPrefix + agentName);
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] ForgetAgentEnabledState('{agentName}'): {ex.Message}"); }
        }

        // Pedido explícito del usuario (2026-07-23): el recuerdo on/off de un agente no debe
        // sobrevivir a que se borre su archivo .md — si no, un agente nuevo con el mismo nombre
        // heredaría el estado (posiblemente ON) de uno que ya no existe, en vez de nacer OFF como
        // corresponde a todo agente recién escaneado. Se llama en cada /agent (list/on/off), que ya
        // reescanea las carpetas antes — currentAgents es siempre la lista fresca post-reescaneo.
        private void PruneStaleAgentEnabledKeys(IReadOnlyList<AgentDefinition> currentAgents)
        {
            if (_settingsSvc == null || _session == null) return;
            try
            {
                var known = new HashSet<string>(
                    (currentAgents ?? new List<AgentDefinition>()).Select(a => a.Name),
                    StringComparer.OrdinalIgnoreCase);

                var keys = _settingsSvc.ReadStatKeysWithPrefixWithEnv(
                    _session.KbPath, _session.EnvironmentPath, AgentEnabledKeyPrefix);

                foreach (var key in keys)
                {
                    var name = key.Substring(AgentEnabledKeyPrefix.Length);
                    if (known.Contains(name)) continue;
                    _settingsSvc.DeleteStatWithEnv(_session.KbPath, _session.EnvironmentPath, key);
                    Log.Info($"[GxBrain] /agent: recuerdo ON/OFF de '{name}' eliminado (ya no tiene archivo .md).");
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PruneStaleAgentEnabledKeys: " + ex.Message); }
        }

    }
}
