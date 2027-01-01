using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Agents;
using GxBrain.Nexus.Plugin.Mcp.Execution;

namespace GxBrain.Nexus.Plugin
{
    // Solo lectura en los agentes autónomos: no escriben en la KB (mismo chequeo que apply_plan) y lo
    // propuesto queda como plan pendiente, aplicable con su planId al desactivar solo lectura.
    public partial class GxBrainCoordinator
    {
        // "agente::objeto" → planId de la última propuesta retenida. Esos planes no bloquean el objeto
        // para otros agentes (ver IsObjectLockedByActivePlan).
        private readonly ConcurrentDictionary<string, string> _heldAgentPlans
            = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private bool IsAgentReadOnly()
        {
            EnsureSettings();
            return _readonly;
        }

        // Única puerta de escritura de planes de un agente autónomo.
        private ExecuteResult ExecuteAgentPlan(List<ToolCallEntry> actions)
            => IsAgentReadOnly()
                ? new ExecuteResult { Success = false, Error = Msg.ReadOnlyModeActive(_language) }
                : _execEngine.ExecuteOutsidePlan(_session, actions);

        // Saca del batch lo que el agente propuso en vivo sobre este objeto, sin ejecutarlo.
        private List<ToolCallEntry> TakeAgentBatch(string objType, string objName)
        {
            var objKey = (objType ?? "?") + ":" + (objName ?? "?");
            return _pendingBatch != null && _pendingBatch.TryRemove(objKey, out var actions) && actions != null
                ? actions
                : new List<ToolCallEntry>();
        }

        private string StoreAgentProposal(string agentName, string objType, string objName, List<ToolCallEntry> actions)
        {
            var key = agentName + "::" + AgentKeyOf(objType, objName);
            if (_heldAgentPlans.TryGetValue(key, out var previous)) _validatedPlans.TryRemove(previous, out _);
            var planId = Guid.NewGuid().ToString("N");
            _heldAgentPlans[key] = planId;
            _validatedPlans[planId] = actions;   // sin vigencia registrada: apply_plan lo revalida
            _mcpServer?.RegisterValidatedPlan(planId);
            Log.Info($"[GxBrain] Agente '{agentName}': solo lectura, propuesta para {objType}:{objName} retenida ({actions.Count} acción(es), planId={planId}).");
            return planId;
        }

        private void HoldAgentProposal(AgentDefinition agent, string objType, string objName,
            List<ToolCallEntry> actions, string explanation)
        {
            var planId = StoreAgentProposal(agent.Name, objType, objName, actions);
            var lines = new List<string> { WebUtility.HtmlEncode(Msg.ReadOnlyKeepsPlan(_language, planId)) };
            lines.AddRange(actions.Select(a => WebUtility.HtmlEncode("- " + a.Tool)));
            if (!string.IsNullOrWhiteSpace(explanation)) lines.Add(explanation);
            PostAgentMessageCollapsed(agent, $"{objType}:{objName}: {Msg.ReadOnlyModeActive(_language)}",
                string.Join("<br>", lines));
        }

        // Acciones finales del modelo pasadas por los mismos filtros que antes de ejecutarlas (política,
        // sintaxis y conversión a comentario). Lista vacía si no pasan: el camino normal informa el motivo.
        private List<ToolCallEntry> FilterAgentFinalActions(AgentDefinition agent, AgentWriteContext writeCtx,
            List<ToolCallEntry> actions, string objType, string objName)
        {
            var none = new List<ToolCallEntry>();
            if (actions == null || actions.Count == 0 || !agent.CanWrite) return none;
            var verdicts = AgentWritePolicy.EvaluateActions(actions, writeCtx, n => AgentWritePolicy.Classify(_toolsWrapper, n));
            if (verdicts.Any(v => !v.decision.Allowed)) return none;
            if (ValidateAgentProposedCode(agent, actions, objType, objName).Count > 0) return none;
            return agent.Commented ? ConvertAgentActionsToCommentedSuggestions(agent, actions, out _) : actions;
        }
    }
}
