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

        // Mensaje simple (sin acciones/botones) para que el usuario vea SIEMPRE que un agente corrió,
        // haya propuesto algo o no — antes esto quedaba solo en el log, invisible en el chat. Sin
        // colapsar: se usa cuando el agente SÍ tuvo efecto (dejó una sugerencia, corrida exitosa) — el
        // usuario necesita ver ese contenido de entrada, sin un clic extra.
        private void PostAgentMessage(AgentDefinition agent, string text)
        {
            PostAgentMessageCore(agent, text);
        }

        // Mismo mensaje de agente, pero COLAPSADO por defecto: un resumen corto siempre visible +
        // el detalle oculto hasta que el usuario hace clic (toggle manual por JS — ver
        // toggleAgentCollapse en IeChatHtmlBuilder.cs; el motor real del panel, IE11 embebido, NO
        // soporta <details>/<summary> nativo, verificado contra fuentes reales antes de asumirlo).
        // Uso: agentes SIN efecto (nada que proponer, descartado, interrumpido, ya avisado) — pedido
        // explícito del usuario (2026-07-22): estas tarjetas eran las que más ensuciaban el resumen
        // visual del chat sin aportar nada a simple vista.
        private void PostAgentMessageCollapsed(AgentDefinition agent, string summary, string detail)
        {
            var body = "<div class='agent-collapse'>" +
                "<div class='agent-collapse-summary' onclick='toggleAgentCollapse(this)'>" +
                "<span class='agent-collapse-arrow'>&#9656;</span> " + summary +
                "</div><div class='agent-collapse-detail'>" + detail + "</div></div>";
            PostAgentMessageCore(agent, body);
        }

        private void PostAgentMessageCore(AgentDefinition agent, string bodyHtml)
        {
            try
            {
                var panelJson = BuildPanelJson(bodyHtml, 0, 0, 0m);
                PostPhaseResult(panelJson, header: $"🤖 Agente automático «{agent.Name}»:<br><br>");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] PostAgentMessage('{agent.Name}'): {ex.Message}"); }
        }

        private void PostAgentProgress(string agentRunKey, string label, string status)
        {
            try
            {
                _iePanel?.SendToJs(new { type = "agentProgress", agentRunKey, label, status });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PostAgentProgress: " + ex.Message); }
        }

        // Empuja la lista de corridas de agente EN CURSO al panel (#agentStatus) — visible tanto en
        // el welcome screen como durante el chat, misma área, persiste hasta que se vacía sola.
        private void PushAgentStatus()
        {
            try
            {
                var allRunning = _activeAgentRuns.Values.ToList();
                var running = allRunning.Select(r => new { label = r.Label, @object = r.Object, startedAt = r.StartedAtUnixMs }).ToList();
                var waiting = _coord.DeferredCount;
                _iePanel?.SendToJs(new { type = "agentStatus", running, waiting });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PushAgentStatus: " + ex.Message); }
        }

        // ¿El objeto tiene cambios sin grabar ("*" en el editor)? Mismo patrón de lookup que
        // TryOpenAffectedObjects (GxBrainCoordinator.PhaseValidation.cs) para resolver el KBObject
        // real por nombre+tipo antes de consultar el documento abierto.
        private bool IsObjectDirty(string objName, string objType)
        {
            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                var kbObj = model?.Objects.GetAll().FirstOrDefault(o =>
                    string.Equals(o.Name, objName, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(objType) || string.Equals(o.TypeDescriptor?.Name, objType, StringComparison.OrdinalIgnoreCase)));
                var docMgr = UIServices.DocumentManager;
                if (kbObj != null && docMgr != null && docMgr.IsOpenDocument(kbObj, out var doc) && doc != null)
                    return doc.Dirty;
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] IsObjectDirty('{objType}:{objName}'): {ex.Message}"); }
            return false;
        }

    }
}
