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
using GxBrain.Nexus.Plugin.Agents;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Resuelve /agent list|on|off <índice> — nunca pasa por el LLM. El índice es la posición
        // 1..N en _agentLoader.All (mismo orden en que se cargaron: carpeta del plugin primero,
        // después la de la KB, alfabético dentro de cada una) — pedido explícito del usuario
        // (2026-07-21): invocar por índice, no por nombre, porque el nombre puede ser largo.
        // Válido mientras no cambie el set de archivos .md entre un /agent list y el on/off
        // siguiente (si cambia, un nuevo /agent list muestra los índices actualizados).
        private string HandleAgentToggleCommand(string action, string indexArg)
        {
            // Recarga bajo demanda: reescanea las dos carpetas de agentes (plugin + KB) en cada
            // invocacion de /agent, para que los .md creados con GeneXus ya corriendo se vean sin
            // reiniciar. Escaneo de pocos KB, comando manual y poco frecuente — costo despreciable.
            // Si falla, se conserva la instancia previa (mejor listar algo viejo que romper el comando).
            try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentToggleCommand (reload AgentLoader): " + ex.Message); }

            // Limpieza contra el escaneo fresco recién hecho arriba — ver PruneStaleAgentEnabledKeys.
            PruneStaleAgentEnabledKeys(_agentLoader?.All);

            if (string.IsNullOrEmpty(action))
                return "Comandos de /agent:<br>" +
                    "• <code>/agent list</code> — lista los agentes autónomos de esta KB con su índice y estado.<br>" +
                    "• <code>/agent on &lt;índice&gt;</code> — habilita el agente de ese índice.<br>" +
                    "• <code>/agent off &lt;índice&gt;</code> — deshabilita el agente de ese índice (no vuelve a dispararse hasta que lo reactives).<br>" +
                    "• <code>/agent new &lt;descripción&gt;</code> — crea un agente nuevo. Describe en palabras qué debe hacer y el LLM genera el archivo .md.<br>" +
                    "El índice es el número de la tabla que muestra <code>/agent list</code>, no el nombre del agente. " +
                    "También acepta una lista separada por coma (ej. <code>1,3,6</code>) o <code>all</code> para todos los agentes.";

            if (_agentLoader == null || _agentLoader.All.Count == 0)
                return "No hay agentes autónomos cargados en esta KB.";

            var agents = _agentLoader.All;

            if (action == "list")
                return BuildAgentListHtml(agents);

            bool enable = action == "on";
            var estado = enable ? "ON" : "OFF";

            if (string.IsNullOrWhiteSpace(indexArg))
                return $"Falta el índice. Usa /agent {action} &lt;índice&gt;, una lista (1,3,6) o all (1 a {agents.Count}).";

            var validos = new List<int>();
            var invalidos = new List<string>();

            if (indexArg.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 1; i <= agents.Count; i++) validos.Add(i);
            }
            else
            {
                var vistos = new HashSet<int>();
                foreach (var raw in indexArg.Split(','))
                {
                    var tok = raw.Trim();
                    if (tok.Length == 0) continue;
                    if (int.TryParse(tok, out int n) && n >= 1 && n <= agents.Count)
                    {
                        if (vistos.Add(n)) validos.Add(n);
                    }
                    else
                    {
                        invalidos.Add(tok);
                    }
                }
            }

            if (validos.Count == 0 && invalidos.Count == 0)
                return $"Falta el índice. Usa /agent {action} &lt;índice&gt;, una lista (1,3,6) o all (1 a {agents.Count}).";

            foreach (var idx in validos)
            {
                SetAgentEnabled(agents[idx - 1].Name, enable);
                if (!enable) OnAgentDisabled(agents[idx - 1].Name);
            }

            if (validos.Count == 0)
                return $"Ningún índice válido. Ignorado(s) (1 a {agents.Count}): {string.Join(", ", invalidos)}. Usa /agent list para ver los números.";

            var nombresValidos = string.Join(", ", validos.Select(i => "«" + agents[i - 1].Name + "»"));

            if (validos.Count == 1 && invalidos.Count == 0)
                return $"Agente «{agents[validos[0] - 1].Name}» ahora está {estado}.<br><br>" + BuildAgentListHtml(agents);

            if (invalidos.Count == 0)
                return $"{validos.Count} agentes ahora están {estado}: {nombresValidos}.<br><br>" + BuildAgentListHtml(agents);

            return $"{validos.Count} agente(s) ahora {estado}: {nombresValidos}. Ignorado(s) por no ser un índice válido (1 a {agents.Count}): {string.Join(", ", invalidos)}.<br><br>" + BuildAgentListHtml(agents);
        }

        // /agent off (issue #5, "activar = autorizar" vale solo mientras el agente está ON): revoca la política de sus
        // corridas en vuelo (cualquier escritura posterior se rechaza), cancela su llamada al LLM y descarta sus corridas
        // diferidas/encoladas. NO revierte lo que ya aplicó (los cambios ya hechos quedan; se deshacen con el historial
        // de GeneXus). Best-effort con log; nunca debe tumbar el comando.
        private void OnAgentDisabled(string agentName)
        {
            try
            {
                foreach (var kv in _agentRunHandles.ToArray())
                {
                    var h = kv.Value;
                    if (h?.Context == null || !string.Equals(h.Context.AgentName, agentName, StringComparison.OrdinalIgnoreCase)) continue;
                    h.Context.Revoke();
                    var cancelled = false;
                    try { cancelled = h.Client != null && h.Client.CancelRun(h.CurrentSessionId); }
                    catch (Exception ex) { Log.Warn($"[GxBrain] /agent off: CancelRun('{h.CurrentSessionId}') falló: {ex.Message}"); }
                    Log.Info($"[GxBrain] /agent off: agente '{agentName}' desactivado con corrida en vuelo sobre {h.Context.ObjectType}:{h.Context.ObjectName} — política revocada, LLM cancelado={cancelled}.");
                }

                var removedCoord = _coord.RemoveDeferredFor(agentName);
                var removedAwaiting = 0;
                lock (_agentStateLock)
                {
                    foreach (var key in _agentsAwaitingObjectUnlock.Keys.ToList())
                    {
                        removedAwaiting += _agentsAwaitingObjectUnlock[key].RemoveAll(d => string.Equals(d.Agent?.Name, agentName, StringComparison.OrdinalIgnoreCase));
                        if (_agentsAwaitingObjectUnlock[key].Count == 0) _agentsAwaitingObjectUnlock.Remove(key);
                    }
                }
                if (removedCoord + removedAwaiting > 0)
                    Log.Info($"[GxBrain] /agent off: agente '{agentName}': {removedCoord + removedAwaiting} corrida(s) diferida(s)/encolada(s) descartada(s).");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] OnAgentDisabled('{agentName}'): {ex.Message}"); }
        }

        // Tabla HTML de agentes con estado ON/OFF — usada por /agent list y como resumen al final
        // de on/off. El panel renderiza HTML, no markdown.
        private string BuildAgentListHtml(IReadOnlyList<AgentDefinition> agents)
        {
            var pluginKnowledgePath = ComputeKnowledgePath();
            var sb = new StringBuilder();
            sb.Append("<table><thead><tr><th>#</th><th>Agente</th><th>Alcance</th><th>Origen</th><th>Estado</th></tr></thead><tbody>");
            for (int i = 0; i < agents.Count; i++)
            {
                var on = IsAgentEnabled(agents[i].Name);
                var dotColor = on ? "#2ecc71" : "#e74c3c";
                var isGlobal = !string.IsNullOrEmpty(pluginKnowledgePath)
                    && !string.IsNullOrEmpty(agents[i].SourcePath)
                    && agents[i].SourcePath.StartsWith(pluginKnowledgePath, StringComparison.OrdinalIgnoreCase);
                // Mostrar SIEMPRE el estado ON/OFF, incluso cuando el agente es INVALID — antes
                // esta rama pisaba por completo el ON/OFF, así que alternar /agent on|off sobre un
                // agente inválido (el toggle en sí funciona igual, no depende de IsValid) nunca se
                // reflejaba en la tabla y parecía que el comando no hacía nada.
                var estadoOnOff = $"<span style=\"color:{dotColor};\">&#9679;</span> " + (on ? "ON" : "OFF");
                var estado = agents[i].IsValid
                    ? estadoOnOff
                    : $"<span style=\"color:#e67e22;\" title=\"{WebUtility.HtmlEncode(agents[i].InvalidReason ?? "")}\">&#9888; INVALID</span> ({estadoOnOff})";
                sb.Append("<tr><td>").Append(i + 1).Append("</td><td>")
                  .Append(WebUtility.HtmlEncode(agents[i].Name)).Append("</td><td>")
                  .Append(isGlobal ? "GLOBAL" : "KB").Append("</td><td>")
                  .Append(agents[i].Trigger == AgentTrigger.OnManual ? "Manual" : "Automático").Append("</td><td>")
                  .Append(estado)
                  .Append("</td></tr>");
            }
            sb.Append("</tbody></table>");
            return sb.ToString();
        }

        private string HandleAgentRunCommand(string agentName, string scope)
        {
            if (string.IsNullOrWhiteSpace(agentName))
            {
                var manualAgents = _agentLoader?.All
                    .Where(a => a.Trigger == AgentTrigger.OnManual)
                    .ToList();
                if (manualAgents == null || manualAgents.Count == 0)
                    return "No hay agentes manuales disponibles para ejecutar. Usa /agent list para ver todos los agentes.";

                _agentRunPicker = new AgentRunPickerState
                {
                    Agents = manualAgents,
                    Scope = string.IsNullOrWhiteSpace(scope) ? "kb" : scope
                };
                return "<b>Selecciona el agente manual a ejecutar:</b><br><br>" +
                    BuildAgentRunPickerHtml(manualAgents) +
                    "<br>Ingresá el número del agente (1 a " + manualAgents.Count + ").";
            }

            if (_agentLoader == null || _agentLoader.All.Count == 0)
                return "No hay agentes cargados.";

            var agent = _agentLoader.All.FirstOrDefault(a =>
                string.Equals(a.Name, agentName, StringComparison.OrdinalIgnoreCase));
            if (agent == null)
                return $"Agente '{agentName}' no encontrado. Usa /agent list para ver los disponibles.";

            if (!agent.IsValid)
                return $"El agente '{agent.Name}' no es válido: {agent.InvalidReason}";

            if (!IsAgentEnabled(agent.Name))
                return $"El agente '{agent.Name}' está deshabilitado. Usa /agent on &lt;índice&gt; para habilitarlo.";

            if (_toolsWrapper == null)
                return "Motor de herramientas no disponible.";

            List<(string objName, string objType)> objetos = new List<(string, string)>();
            var tiposABuscar = (agent.ObjectTypes != null && agent.ObjectTypes.Count > 0)
                ? agent.ObjectTypes
                // Sin tipos configurados: todos los tipos de objeto, menos los atributos (no son objetos
                // sobre los que corra un agente y una KB tiene miles).
                : GxBrain.Nexus.Tools.Tools.Registry.KbObjectPartRegistry.AllTypes
                    .Where(t => !string.Equals(t, GxBrain.Core.Tools.ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            try
            {
                foreach (var tipoBuscado in tiposABuscar)
                {
                    var r = _toolsWrapper.Invoke("list_objects_by_type", new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "objectType", tipoBuscado },
                        { "maxResults", 10000 }
                    }, _session);
                    if (r?.Success != true || r.Data == null) continue;

                    var jo = Newtonsoft.Json.Linq.JObject.FromObject(r.Data);
                    var arr = jo["objects"] as Newtonsoft.Json.Linq.JArray;
                    if (arr == null) continue;

                    foreach (var o in arr)
                    {
                        var name = o["name"]?.ToString();
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        if (scope.StartsWith("module:", StringComparison.OrdinalIgnoreCase))
                        {
                            var mod = o["module"]?.ToString() ?? "";
                            var filter = scope.Substring(7).Trim();
                            if (!string.Equals(mod, filter, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        else if (scope.StartsWith("folder:", StringComparison.OrdinalIgnoreCase))
                        {
                            var fol = o["folder"]?.ToString() ?? "";
                            var filter = scope.Substring(7).Trim();
                            if (fol.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        }

                        objetos.Add((name, tipoBuscado));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] HandleAgentRunCommand: error listando objetos: {ex.Message}");
                return "Error al listar objetos de la KB: " + ex.Message;
            }

            if (objetos.Count == 0)
                return $"No se encontraron objetos que coincidan con el agente '{agent.Name}' (scope={scope}).";

            Log.Info($"[GxBrain] /agent run {agentName}: disparando sobre {objetos.Count} objeto(s).");
            foreach (var (objName, objType) in objetos)
                TriggerAgents(AgentTrigger.OnManual, objName, objType);

            return $"Agente <b>{WebUtility.HtmlEncode(agent.Name)}</b> disparado sobre {objetos.Count} objeto(s) (scope={scope}).<br>Se ejecutará en segundo plano.";
        }

        private string BuildAgentRunPickerHtml(List<AgentDefinition> agents)
        {
            var pluginKnowledgePath = ComputeKnowledgePath();
            var sb = new StringBuilder();
            sb.Append("<table><thead><tr><th>#</th><th>Agente</th><th>Alcance</th><th>Estado</th></tr></thead><tbody>");
            for (int i = 0; i < agents.Count; i++)
            {
                var on = IsAgentEnabled(agents[i].Name);
                var dotColor = on ? "#2ecc71" : "#e74c3c";
                var isGlobal = !string.IsNullOrEmpty(pluginKnowledgePath)
                    && !string.IsNullOrEmpty(agents[i].SourcePath)
                    && agents[i].SourcePath.StartsWith(pluginKnowledgePath, StringComparison.OrdinalIgnoreCase);
                // Mostrar SIEMPRE el estado ON/OFF, incluso cuando el agente es INVALID — antes
                // esta rama pisaba por completo el ON/OFF, así que alternar /agent on|off sobre un
                // agente inválido (el toggle en sí funciona igual, no depende de IsValid) nunca se
                // reflejaba en la tabla y parecía que el comando no hacía nada.
                var estadoOnOff = $"<span style=\"color:{dotColor};\">&#9679;</span> " + (on ? "ON" : "OFF");
                var estado = agents[i].IsValid
                    ? estadoOnOff
                    : $"<span style=\"color:#e67e22;\" title=\"{WebUtility.HtmlEncode(agents[i].InvalidReason ?? "")}\">&#9888; INVALID</span> ({estadoOnOff})";
                sb.Append("<tr><td>").Append(i + 1).Append("</td><td>")
                  .Append(WebUtility.HtmlEncode(agents[i].Name)).Append("</td><td>")
                  .Append(isGlobal ? "GLOBAL" : "KB").Append("</td><td>")
                  .Append(estado)
                  .Append("</td></tr>");
            }
            sb.Append("</tbody></table>");
            return sb.ToString();
        }

        internal string ProcessAgentRunPicker(string userInput)
        {
            if (_agentRunPicker == null)
                return "Selector de agente inactivo.";

            if (!int.TryParse(userInput.Trim(), out int idx) || idx < 1 || idx > _agentRunPicker.Agents.Count)
            {
                return "<span style=\"color:#e74c3c;\">Número inválido.</span> Ingresá un número entre 1 y " +
                    _agentRunPicker.Agents.Count + ".<br><br>" +
                    BuildAgentRunPickerHtml(_agentRunPicker.Agents);
            }

            var agent = _agentRunPicker.Agents[idx - 1];
            var scope = _agentRunPicker.Scope;
            _agentRunPicker = null;
            return HandleAgentRunCommand(agent.Name, scope);
        }

        private static readonly string[] _connectionErrorPatterns =
        {
            "error de conexión", "no se pudo conectar", "servidor no responde",
            "no responde", "conexión rechazada", "unable to connect",
            "connection error", "server.*not.*running", "mcp.*server.*down",
            "not accessible", "no está disponible", "servidor.*no está",
            "gxbrain.*no responde", "no se pudo establecer conexión",
            "herramientas.*no.*disponibles", "tools.*not.*available"
        };

        private static bool IsConnectionErrorConfabulation(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var lower = text.ToLowerInvariant();
            foreach (var pattern in _connectionErrorPatterns)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(lower, pattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return true;
            }
            return false;
        }

    }
}
