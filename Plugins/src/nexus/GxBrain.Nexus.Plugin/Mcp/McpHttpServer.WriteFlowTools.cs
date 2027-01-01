using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Agents;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    // Manejo de tools/call: despacho de cada tool sintética del flujo de escritura
    // (get_context, validate_plan, get_plan_status, apply_plan, generate_kb_report,
    // propose_phases, confirm_phases, get_phase_status, abort_phases) y de las tools
    // reales del SDK vía IGxToolsWrapper. Ver McpHttpServer.cs para el servidor HTTP
    // (Start/Stop/ListenLoop/HandleRequest) y McpHttpServer.ToolSchemas.cs para los
    // esquemas JSON-Schema que describen estas mismas tools al LLM.
    public partial class McpHttpServer
    {
        // generate_kb_report pedido por un cliente externo (ver HandleToolCall).
        private const string DocsNotForExternalClients =
            "generate_kb_report no está disponible desde un cliente externo: redacta cada sección con el modelo " +
            "configurado en el panel de GeneXus, y GxBrain no usa un modelo propio por detrás del cliente. " +
            "Genera la documentación desde el panel de GeneXus 18 (GeneXus 16 no tiene panel). Desde aquí puedes " +
            "leer los objetos con las tools de lectura y redactar tú la documentación.";

        private McpToolCallResult HandleToolCall(object rawParams, string callerOrigin, out McpError error)
        {
            error = null;
            try
            {
                McpToolCallParams callParams;
                if (rawParams is JObject jObj)
                    callParams = jObj.ToObject<McpToolCallParams>();
                else
                    callParams = JsonConvert.DeserializeObject<McpToolCallParams>(
                        JsonConvert.SerializeObject(rawParams));

                if (callParams == null || string.IsNullOrWhiteSpace(callParams.Name))
                {
                    error = new McpError { Code = -32602, Message = "Parámetros inválidos: falta 'name'." };
                    return null;
                }

                // Login obligatorio con GitHub: sin sesión solo pasan las tools de login (ver McpLoginGate).
                var blocked = McpLoginGate.CheckBlocked(_loginService, callParams.Name);
                if (blocked != null) return blocked;

                // Clientes externos: get_context reciente y escrituras solo por validate_plan/apply_plan.
                var externalBlocked = CheckExternalClient(callParams, callerOrigin);
                if (externalBlocked != null) return externalBlocked;

                // _allowedTools (tools declaradas del servidor dedicado de un agente) también se aplica en
                // tools/call, incluidas las tools sintéticas — antes solo filtraba tools/list.
                if (!IsToolInAllowedList(callParams.Name))
                {
                    Log.Warn($"[MCP] tools/call '{callParams.Name}' rechazada: no está en las tools declaradas de este servidor.");
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text",
                            Text = $"La herramienta '{callParams.Name}' no está disponible en esta sesión." } },
                        IsError = false
                    };
                }

                // Política de escritura de agentes (issue #5): en el servidor dedicado de una corrida de agente,
                // TODA llamada pasa por AgentWritePolicy con el contexto de esa corrida (objeto disparador).
                // Fail-closed: sin contexto no hay política de agente (el servidor compartido es solo del chat).
                if (_agentContext != null)
                {
                    var kind = AgentWritePolicy.Classify(_tools, callParams.Name);
                    var decision = AgentWritePolicy.Evaluate(callParams.Name, callParams.Arguments, _agentContext, kind, AgentCallPath.LiveMcp);
                    if (!decision.Allowed)
                    {
                        return new McpToolCallResult
                        {
                            Content = new List<McpContent> { new McpContent { Type = "text",
                                Text = $"La herramienta '{callParams.Name}' no está permitida para este agente: {decision.Reason} " +
                                       "Trabaja solo sobre el objeto que te disparó y con las tools que ves en la lista." } },
                            IsError = false
                        };
                    }
                }

                // Tool sintética get_context: entrega el envelope de cortex (RAG + skills + objeto + reglas).
                if (string.Equals(callParams.Name, ContextToolName, StringComparison.OrdinalIgnoreCase))
                {
                    string promptArg = null;
                    if (callParams.Arguments != null && callParams.Arguments.TryGetValue("prompt", out var pv))
                        promptArg = pv is JToken jt ? jt.ToString() : pv?.ToString();

                    // callerOrigin real (header X-GxBrain-Origin): el Chat también llama get_context
                    // mid-turno (la regla general se lo pide como primer paso) — antes esto SIEMPRE
                    // devolvía instrucciones de Terminal ("MODO TERMINAL... texto natural, sin JSON"),
                    // contradiciendo el modo real del turno y confundiendo al modelo (bug real: abortó
                    // un plan de fases en curso por esa contradicción). Sin header (config vieja):
                    // "terminal", igual comportamiento que siempre tuvo.
                    // newRequest (opcional, por defecto false): true solo si el usuario pidió algo nuevo al terminar el pedido anterior.
                    bool newRequestArg = false;
                    if (callParams.Arguments != null && callParams.Arguments.TryGetValue("newRequest", out var nv))
                        newRequestArg = nv is bool nb ? nb : string.Equals(nv?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
                    _newRequestHandler?.Invoke(newRequestArg);

                    var envelope = _promptContext?.Invoke(promptArg ?? "", "", callerOrigin ?? "terminal");
                    var md = envelope?.Markdown ?? "(contexto no disponible)";
                    var notice = _contextNoticeProvider?.Invoke();
                    if (!string.IsNullOrWhiteSpace(notice)) md = notice + "\n\n" + md;
                    if (envelope?.Markdown != null)
                    {
                        md = WithUpdateNotice(md, callerOrigin); // versión nueva, una vez por sesión
                        RecordExternalContext(callerOrigin);
                    }
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = md } },
                        IsError = false
                    };
                }

                // Tools sintéticas del flujo de escritura: el coordinator valida/corrige (validate_plan)
                // y aplica con diff (apply_plan). Se pasan los argumentos crudos como JSON.
                if (string.Equals(callParams.Name, ValidatePlanToolName, StringComparison.OrdinalIgnoreCase) && _validatePlan != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var isAgent = _agentContext != null;
                    if (isAgent)
                    {
                        var planId = Guid.NewGuid().ToString("N");
                        var capturedPlan = _validatePlan;
                        var capturedOrigin = callerOrigin;
                        var capturedStore = _pendingAsyncPlanResults;
                        var capturedTimes = _pendingAsyncPlanTimes;
                        capturedTimes[planId] = DateTime.Now;
                        var validateThread = new System.Threading.Thread(() =>
                        {
                            try
                            {
                                var result = capturedPlan(argsJson, capturedOrigin) ?? "(sin resultado de validación)";
                                capturedStore[planId] = result;
                            }
                            catch (Exception ex)
                            {
                                Log.Error($"[MCP] Async validate_plan '{planId}' falló.", ex);
                                capturedStore[planId] = "Error de validación: " + ex.Message;
                            }
                        });
                        validateThread.SetApartmentState(System.Threading.ApartmentState.STA);
                        validateThread.IsBackground = true;
                        validateThread.Start();
                        Log.Info($"[MCP] validate_plan asíncrono iniciado (agente): planId={planId}.");
                        return new McpToolCallResult
                        {
                            Content = new List<McpContent> { new McpContent { Type = "text", Text = JsonConvert.SerializeObject(new { status = "validating", planId }) } },
                            IsError = false
                        };
                    }
                    var planText = _validatePlan(argsJson, callerOrigin) ?? "(sin resultado de validación)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = planText } },
                        IsError = false
                    };
                }

                if (string.Equals(callParams.Name, GetPlanStatusToolName, StringComparison.OrdinalIgnoreCase))
                {
                    var pId = (callParams.Arguments?.TryGetValue("planId", out var pid) == true) ? pid?.ToString() : null;
                    if (string.IsNullOrWhiteSpace(pId))
                        return new McpToolCallResult { Content = new List<McpContent> { new McpContent { Type = "text", Text = JsonConvert.SerializeObject(new { error = "planId es requerido." }) } }, IsError = false };
                    CleanupExpiredAsyncPlanResults();
                    if (_pendingAsyncPlanResults.TryRemove(pId, out var storedResult))
                    {
                        _pendingAsyncPlanTimes.TryRemove(pId, out _);
                        return new McpToolCallResult
                        {
                            Content = new List<McpContent> { new McpContent { Type = "text", Text = storedResult } },
                            IsError = false
                        };
                    }
                    // Fix (2026-08-01): un planId que nunca fue registrado por un validate_plan real
                    // (ej. inventado por el LLM a partir de otro campo de respuesta, como pasó con
                    // "pending_0" tras un suggest_code_hunks) antes contestaba "validating" para
                    // siempre — el agente quedaba en un loop de polling hasta el watchdog de 120s.
                    // _pendingAsyncPlanTimes tiene una entrada desde el momento en que validate_plan
                    // async se llamó (línea capturedTimes[planId]=... arriba) hasta que se consume o
                    // expira — si el id no está ni ahí, nunca existió.
                    if (!_pendingAsyncPlanTimes.ContainsKey(pId))
                    {
                        return new McpToolCallResult
                        {
                            Content = new List<McpContent> { new McpContent { Type = "text", Text = JsonConvert.SerializeObject(new {
                                status = "unknown_plan_id",
                                error = $"El planId '{pId}' no corresponde a ninguna validación iniciada con validate_plan. " +
                                        "No sigas consultando este id. Si ya usaste suggest_code_hunks para proponer el cambio, " +
                                        "esa propuesta ya quedó registrada — no necesitas validate_plan ni get_plan_status."
                            }) } },
                            IsError = false
                        };
                    }
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = JsonConvert.SerializeObject(new { status = "validating" }) } },
                        IsError = false
                    };
                }

                if (string.Equals(callParams.Name, ApplyPlanToolName, StringComparison.OrdinalIgnoreCase) && _applyPlan != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var planText = _applyPlan(argsJson) ?? "(sin resultado al aplicar)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = planText } },
                        IsError = false
                    };
                }

                // Pipeline de documentación por secciones (Chat y Terminal).
                if (string.Equals(callParams.Name, RunDocsToolName, StringComparison.OrdinalIgnoreCase) && _runDocs != null)
                {
                    // El pipeline redacta cada sección con el LLM interno (modelo del panel). Un cliente
                    // externo no lo dispara: GxBrain no usa un modelo propio por detrás del cliente.
                    if (!GxBrain.Core.Validation.CorrectionPolicy.AllowsInternalLlm(callerOrigin, _agentContext != null))
                        return new McpToolCallResult
                        {
                            Content = new List<McpContent> { new McpContent { Type = "text", Text = DocsNotForExternalClients } },
                            IsError = true
                        };
                    var docsArgs = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var docsText = _runDocs(docsArgs) ?? "(sin resultado al iniciar la documentación)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = docsText } },
                        IsError = false
                    };
                }

                // Tools sintéticas del pipeline de fases (Terminal) — mismo delegado-hacia-Coordinator
                // que validate_plan/apply_plan, texto plano de ida y vuelta.
                if (string.Equals(callParams.Name, ProposePhasesToolName, StringComparison.OrdinalIgnoreCase) && _proposePhases != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var phaseText = _proposePhases(argsJson, callerOrigin) ?? "(sin resultado al proponer fases)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = phaseText } },
                        IsError = false
                    };
                }

                if (string.Equals(callParams.Name, ConfirmPhasesToolName, StringComparison.OrdinalIgnoreCase) && _confirmPhases != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var phaseText = _confirmPhases(argsJson, callerOrigin) ?? "(sin resultado al confirmar fases)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = phaseText } },
                        IsError = false
                    };
                }

                if (string.Equals(callParams.Name, GetPhaseStatusToolName, StringComparison.OrdinalIgnoreCase) && _phaseStatus != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var phaseText = _phaseStatus(argsJson) ?? "(sin resultado de estado de fases)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = phaseText } },
                        IsError = false
                    };
                }

                if (string.Equals(callParams.Name, AbortPhasesToolName, StringComparison.OrdinalIgnoreCase) && _abortPhases != null)
                {
                    var argsJson = JsonConvert.SerializeObject(callParams.Arguments ?? new Dictionary<string, object>());
                    var phaseText = _abortPhases(argsJson) ?? "(sin resultado al abortar fases)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = phaseText } },
                        IsError = false
                    };
                }

                // Tools internas (p. ej. copy_variables, solo para el DryRun): no están en tools/list y el
                // modelo tampoco puede invocarlas por nombre.
                if (InternalToolNames.IsInternal(callParams.Name))
                {
                    error = new McpError
                    {
                        Code = -32601,
                        Message = $"Tool '{callParams.Name}' no disponible."
                    };
                    return null;
                }

                // Convertir JToken values a tipos primitivos para compatibilidad con GetString/GetBool/GetInt.
                var args = callParams.Arguments != null
                    ? callParams.Arguments.ToDictionary(
                        kv => kv.Key,
                        kv => kv.Value is JToken jt ? (object)jt.ToString() : kv.Value)
                    : new Dictionary<string, object>();

                ToolResult toolResult;

                // Escritura: se rutea por el pipeline (DryRun → Execute) vía el writeExecutor del
                // Coordinator. Si no hay executor, se rechaza (el LLM lo propone para aprobación).
                if (_tools.IsWriteTool(callParams.Name))
                {
                    if (_writeExecutor == null)
                    {
                        error = new McpError
                        {
                            Code = -32603,
                            Message = $"Tool '{callParams.Name}' es de escritura y no hay ejecutor disponible."
                        };
                        return null;
                    }
                    toolResult = _writeExecutor(callParams.Name, args, _session);
                }
                else
                {
                    // Antes de leer, flushear el batch de escrituras pendientes para que la lectura vea
                    // el estado real de la KB (el batch ya se aplicó si el usuario aprobó el diff).
                    _preReadAction?.Invoke();
                    toolResult = _tools.Invoke(callParams.Name, args, _session);
                }
                var text = toolResult.Success
                    ? JsonConvert.SerializeObject(toolResult.Data, Formatting.None)
                    : toolResult.Error;

                return new McpToolCallResult
                {
                    Content = new List<McpContent> { new McpContent { Type = "text", Text = text } },
                    IsError = !toolResult.Success
                };
            }
            catch (Exception ex)
            {
                Log.Error("Error en HandleToolCall.", ex);
                error = new McpError { Code = -32603, Message = ex.Message };
                return null;
            }
        }

        private void CleanupExpiredAsyncPlanResults()
        {
            if (_pendingAsyncPlanResults.Count <= 50) return;
            var cutoff = DateTime.Now.AddMinutes(-5);
            var expired = _pendingAsyncPlanTimes
                .Where(kv => kv.Value < cutoff)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in expired)
            {
                _pendingAsyncPlanResults.TryRemove(key, out _);
                _pendingAsyncPlanTimes.TryRemove(key, out _);
            }
        }
    }
}
