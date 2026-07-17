using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Server que opencode (host/client MCP) llama. Un solo <see cref="HttpListener"/> en el puerto
    /// 5100+hash (el de <c>mcp_port.txt</c> que apunta <c>opencode.json</c>) sirve:
    /// <list type="bullet">
    /// <item>MCP JSON-RPC: <c>POST /</c> (initialize / tools/list / tools/call) y <c>GET /</c> (SSE).</item>
    /// <item>Contexto: <c>POST /context/prompt</c> → el envelope que llegaría al LLM (mismo que muestra el Chat).</item>
    /// </list>
    /// Lectura ejecuta directo vía <see cref="IGxToolsWrapper"/>; escritura se rechaza (la propuesta/approval
    /// es del flujo de escritura, fuera de alcance de esta capa).
    /// </summary>
    public class McpHttpServer
    {
        private static readonly GxLogger Log = GxLogger.For<McpHttpServer>();

        private readonly IGxToolsWrapper _tools;
        // (prompt, tone, callerOrigin) → envelope. callerOrigin viene del header X-GxBrain-Origin
        // cuando la llamada entra por tools/call (get_context); /context/prompt no lo tiene (llega
        // null, mismo comportamiento Terminal-por-defecto que siempre tuvo ese endpoint).
        private readonly Func<string, string, string, ContextEnvelope> _promptContext;
        private readonly Func<string, Dictionary<string, object>, SessionContext, ToolResult> _writeExecutor;
        // (argsJson, origin) → texto. Igual que _proposePhases: la auto-detección de fases DENTRO de
        // validate_plan necesita saber si origin="chat" para registrar la tarjeta real (_pendingChatPhasePlan)
        // en vez de depender de que el modelo relaye el plan textualmente (bug real, verificado en log).
        private readonly Func<string, string, string> _validatePlan;
        private readonly Func<string, string> _applyPlan;
        // (argsJson, origin) → texto. Ver _confirmPhases para el porqué de threadear origin acá.
        private readonly Func<string, string, string> _proposePhases;
        // (argsJson, origin) → texto. origin viene del header X-GxBrain-Origin de la conexión MCP
        // ("chat" o "terminal", según quién escribió el opencode.json que hizo esta llamada) — así
        // el Coordinator sabe con certeza quién confirmó, sin importar por qué camino de código
        // interno llegó la confirmación (botón del panel o tool MCP llamado por el propio LLM).
        private readonly Func<string, string, string> _confirmPhases;
        private readonly Func<string, string> _phaseStatus;
        private readonly Func<string, string> _abortPhases;
        private readonly Func<string, string> _runDocs;
        private readonly Action _preReadAction;
        private SessionContext _session;
        private HttpListener _listener;
        private Thread _thread;
        private volatile bool _running;

        // Diagnóstico: correlaciona un notifications/cancelled con el tamaño de la última respuesta
        // tools/call de ese mismo requestId — hoy solo vemos "AbortError: The operation was aborted"
        // sin ninguna pista de si coincide con un payload grande. Puramente informativo (no cambia
        // ningún comportamiento); clave = request.Id de la llamada original (string, tal como llega).
        private readonly ConcurrentDictionary<string, (string tool, int bytes, DateTime at)> _recentToolResponses =
            new ConcurrentDictionary<string, (string, int, DateTime)>();

        public int Port { get; private set; }
        public string Url => $"http://localhost:{Port}/";

        public McpHttpServer(IGxToolsWrapper tools,
            Func<string, string, string, ContextEnvelope> promptContext,
            Func<string, Dictionary<string, object>, SessionContext, ToolResult> writeExecutor = null,
            Func<string, string, string> validatePlan = null,
            Func<string, string> applyPlan = null,
            Action preReadAction = null,
            Func<string, string, string> proposePhases = null,
            Func<string, string, string> confirmPhases = null,
            Func<string, string> phaseStatus = null,
            Func<string, string> abortPhases = null,
            Func<string, string> runDocs = null)
        {
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));
            _promptContext = promptContext; // puede ser null: el endpoint /context/prompt devolverá {}
            _writeExecutor = writeExecutor; // si null, las tools de escritura se rechazan
            _validatePlan  = validatePlan;  // valida+corrige el plan (DryRun+Sentinel) ANTES de mostrarlo (Terminal)
            _applyPlan     = applyPlan;     // aplica el plan validado (diff para modify, ejecuta para create)
            _preReadAction = preReadAction; // flush de batch antes de lecturas
            _proposePhases = proposePhases; // propone plan de fases (Terminal) — mismo PhaseOrchestrator que el Chat
            _confirmPhases = confirmPhases; // confirma e inicia el plan de fases propuesto (Terminal)
            _phaseStatus   = phaseStatus;   // consulta el estado del plan de fases en curso (Terminal)
            _abortPhases   = abortPhases;   // cancela el plan de fases en curso y revierte lo aplicado (Terminal)
            _runDocs       = runDocs;       // pipeline de documentación por secciones (Chat y Terminal)
        }

        public void Start(SessionContext session, int port = 0)
        {
            _session = session;
            Port     = port > 0 ? port : FindFreePort();

            _listener = new HttpListener();
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _running = true;

            _thread = new Thread(ListenLoop) { IsBackground = true, Name = "GxBrain-McpHttpServer" };
            _thread.Start();

            Log.Info($"McpHttpServer escuchando en {Url} (MCP + /context/prompt). Tools: {_tools.GetAvailableToolNames().Count()}.");
        }

        public void Stop()
        {
            _running = false;
            try { _listener?.Stop(); }   catch (Exception ex) { Log.Warn($"Stop listener: {ex.Message}"); }
            try { _thread?.Join(2000); } catch (Exception ex) { Log.Warn($"Join thread: {ex.Message}"); }
            Log.Info("McpHttpServer detenido.");
        }

        private void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    var ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
                }
                catch (HttpListenerException) when (!_running) { break; }
                catch (Exception ex)
                {
                    if (_running) Log.Error("Error en McpHttpServer.ListenLoop.", ex);
                }
            }
        }

        private void HandleRequest(HttpListenerContext ctx)
        {
            McpRequest request = null;
            try
            {
                var method = ctx.Request.HttpMethod;
                var path   = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/');
                if (path.Length == 0) path = "/";

                Log.Info($"[MCP-IN] {method} {ctx.Request.Url?.PathAndQuery ?? "/"} ContentType={ctx.Request.ContentType ?? "(none)"}");

                // Endpoint de contexto (REST interno + lo que ve el Terminal): devuelve el envelope al LLM.
                if (method == "POST" && string.Equals(path, "/context/prompt", StringComparison.OrdinalIgnoreCase))
                {
                    HandleContextPrompt(ctx);
                    return;
                }

                // Streamable HTTP (spec MCP): no ofrecemos stream server-initiated por GET → 405.
                // El round-trip va todo por POST: request → response application/json.
                if (method == "GET")
                {
                    ctx.Response.StatusCode = 405; // Method Not Allowed
                    ctx.Response.Headers.Add("Allow", "POST, OPTIONS");
                    ctx.Response.Close();
                    return;
                }

                if (method == "OPTIONS")
                {
                    ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                    ctx.Response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
                    ctx.Response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, Accept");
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                    return;
                }

                string body;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    body = reader.ReadToEnd();

                if (!string.IsNullOrEmpty(body))
                    Log.Info($"[MCP-IN] Body({body.Length}): {body}");

                request = JsonConvert.DeserializeObject<McpRequest>(body);

                object   result = null;
                McpError error  = null;

                Log.Info($"[MCP-IN] Method='{request?.Method}' Id='{request?.Id}'");

                switch (request?.Method)
                {
                    case "initialize":
                        string clientProto = (request.Params as JObject)?["protocolVersion"]?.ToString();
                        result = new McpServerCapabilities
                        {
                            ProtocolVersion = string.IsNullOrWhiteSpace(clientProto) ? "2025-03-26" : clientProto,
                            ServerInfo      = new McpServerInfo { Name = "GxBrain", Version = "3.1" },
                            Capabilities    = new McpCapabilities { Tools = new object() }
                        };
                        break;

                    case "notifications/initialized":
                        ctx.Response.StatusCode = 202; // Accepted (notificación sin respuesta)
                        ctx.Response.Close();
                        return;

                    case "notifications/cancelled":
                        LogCancelledCorrelation(request.Params as JObject);
                        ctx.Response.StatusCode = 202;
                        ctx.Response.Close();
                        return;

                    case "tools/list":
                        result = BuildToolList();
                        break;

                    case "tools/call":
                        // "chat" o "terminal" según el header X-GxBrain-Origin que cada opencode.json
                        // (el del Chat, el de una Terminal conectada) manda en cada request — así se
                        // identifica quién llama sin depender de qué camino de código lo procesó acá.
                        // Sin header (config vieja / cliente MCP ajeno): null, y cada consumidor decide
                        // su propio fallback (hoy, "terminal" — mismo comportamiento que antes de esto).
                        var callerOrigin = ctx.Request.Headers["X-GxBrain-Origin"];
                        // Diagnóstico temporal: confirmar si opencode realmente reenvía el header
                        // 'headers' del opencode.json en cada tools/call, o si solo lo usa para
                        // casos tipo Authorization. Sacar una vez confirmado.
                        Log.Info($"[MCP-DIAG] tools/call name={(request.Params as JObject)?["name"]} " +
                                 $"X-GxBrain-Origin='{callerOrigin ?? "(ausente)"}' " +
                                 $"headers=[{string.Join(",", ctx.Request.Headers.AllKeys)}]");
                        result = HandleToolCall(request.Params, callerOrigin, out error);
                        break;

                    default:
                        error = new McpError { Code = -32601, Message = $"Method not found: {request?.Method}" };
                        break;
                }

                var mcpResp = new McpResponse
                {
                    Id     = request?.Id,
                    Result = error == null ? result : null,
                    Error  = error
                };
                var respJson = JsonConvert.SerializeObject(mcpResp);
                Log.Info($"[MCP-OUT] Method='{request?.Method}' Response({respJson.Length}): {respJson}");
                if (string.Equals(request?.Method, "tools/call", StringComparison.OrdinalIgnoreCase) && request?.Id != null)
                {
                    var toolName = (request.Params as JObject)?["name"]?.ToString() ?? "(?)";
                    _recentToolResponses[request.Id.ToString()] = (toolName, respJson.Length, DateTime.Now);
                    // No debe crecer sin límite en una sesión larga (una entrada por tools/call) — se
                    // poda lo más viejo cuando pasa de 200, no hace falta más precisión para diagnóstico.
                    if (_recentToolResponses.Count > 200)
                    {
                        var oldestKey = _recentToolResponses.OrderBy(kv => kv.Value.at).FirstOrDefault().Key;
                        if (oldestKey != null) _recentToolResponses.TryRemove(oldestKey, out _);
                    }
                }
                WriteResponse(ctx, mcpResp);
            }
            catch (Exception ex)
            {
                Log.Error($"Error procesando request MCP '{request?.Method}'.", ex);
                try
                {
                    WriteResponse(ctx, new McpResponse
                    {
                        Id    = request?.Id,
                        Error = new McpError { Code = -32603, Message = ex.Message }
                    });
                }
                catch { /* respuesta ya cerrada */ }
            }
        }

        // Correlaciona un notifications/cancelled con la respuesta que ya le habíamos mandado a esa
        // MISMA requestId — hoy solo veíamos "AbortError: The operation was aborted" sin ninguna pista
        // de si coincide con un payload grande (ej. get_context). Puramente diagnóstico, no cambia
        // ningún comportamiento del protocolo.
        private void LogCancelledCorrelation(JObject cancelParams)
        {
            var reqId = cancelParams?["requestId"]?.ToString();
            var reason = cancelParams?["reason"]?.ToString() ?? "(sin motivo)";
            if (!string.IsNullOrEmpty(reqId) && _recentToolResponses.TryGetValue(reqId, out var info))
            {
                var elapsedMs = (DateTime.Now - info.at).TotalMilliseconds;
                Log.Warn($"[MCP] notifications/cancelled requestId={reqId} reason='{reason}' — " +
                         $"correlaciona con tools/call '{info.tool}' respondida {elapsedMs:F0}ms antes, " +
                         $"tamaño de esa respuesta={info.bytes} bytes.");
            }
            else
            {
                Log.Debug($"[MCP] notifications/cancelled requestId={reqId ?? "(?)"} reason='{reason}' — sin respuesta previa correlacionable.");
            }
        }

        // POST /context/prompt  body { "prompt": "...", "tone": "..." } → ContextEnvelope.ToJson()
        private void HandleContextPrompt(HttpListenerContext ctx)
        {
            string body;
            using (var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
                body = sr.ReadToEnd();

            string prompt = null, tone = null;
            try
            {
                var j = JObject.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                prompt = (string)j["prompt"];
                tone   = (string)j["tone"];
            }
            catch (Exception ex) { Log.Warn("[MCP] /context/prompt body inválido: " + ex.Message); }

            ContextEnvelope envelope = null;
            // Sin origen: este endpoint es exclusivo del Terminal (opencode nativo lo consume
            // directo, no pasa por tools/call), mismo comportamiento que siempre tuvo.
            try { envelope = _promptContext?.Invoke(prompt ?? "", tone ?? "", "terminal"); }
            catch (Exception ex) { Log.Error("[MCP] /context/prompt: error armando contexto.", ex); }

            WriteJson(ctx, 200, envelope?.ToJson() ?? "{}");
        }

        private const string ContextToolName      = "get_context";
        private const string ValidatePlanToolName   = "validate_plan";
        private const string ApplyPlanToolName      = "apply_plan";
        private const string ProposePhasesToolName  = "propose_phases";
        private const string ConfirmPhasesToolName  = "confirm_phases";
        private const string GetPhaseStatusToolName = "get_phase_status";
        private const string AbortPhasesToolName    = "abort_phases";
        private const string RunDocsToolName        = "generate_kb_report";

        private McpToolListResult BuildToolList()
        {
            var definitions = new List<McpToolDefinition>();

            // Tools sintéticas del flujo de escritura (Terminal): validar ANTES de mostrar, aplicar con diff.
            if (_validatePlan != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ValidatePlanToolName,
                    Description = "Valida y CORRIGE un plan de creación/modificación contra GeneXus (DryRun real + Sentinel) ANTES de mostrárselo al usuario. " +
                                  "OBLIGATORIO: para CREAR o MODIFICAR objetos llamá esta tool PRIMERO con tu plan; presentá al usuario el plan corregido que devuelve (con su planId) y pedí su aprobación. " +
                                  "NO llames las tools de escritura una por una para crear/modificar: usá este flujo (validate_plan → apply_plan).",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["actions"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El plan como STRING de un array JSON: [{\"tool\":\"create_object\",\"parameters\":{...}}, {\"tool\":\"add_event\",\"parameters\":{...}}]. Cada item es una tool de escritura con sus parámetros."
                            }
                        },
                        Required = new List<string> { "actions" }
                    }
                });
            }

            if (_applyPlan != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ApplyPlanToolName,
                    Description = "Aplica un plan YA aprobado por el usuario. Para MODIFICAR abre la ventana de diferencias (diff) en GeneXus y aplica solo si el usuario aprueba el diff; para CREAR ejecuta directo. " +
                                  "Re-valida el plan por seguridad. Llamala SOLO después de que el usuario aprobó el plan que devolvió validate_plan. Pasá el planId que te dio validate_plan.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["planId"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El planId que devolvió validate_plan. Es la forma preferida (aplica exactamente el plan validado)."
                            },
                            ["actions"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "Opcional. Solo si no tenés planId: el plan como STRING de array JSON (igual formato que validate_plan). Se re-valida antes de aplicar."
                            }
                        }
                    }
                });
            }

            // Pipeline de documentación por secciones: el plugin ejecuta la secuencia completa
            // (extracción + redacción sección por sección + visor HTML + SVGs). La misma vía
            // sirve al Chat (/docs) y al Terminal (esta tool).
            if (_runDocs != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = RunDocsToolName,
                    Description = "Genera la documentación completa de la KB (reporte funcional y/o técnico, " +
                                  "con diagramas D2 y visor HTML autocontenido — no genera .md, solo .html + " +
                                  "carpeta SVG/ con cada diagrama suelto) mediante el pipeline por secciones " +
                                  "del plugin. USAR SIEMPRE esta tool cuando el usuario pida documentar la KB o " +
                                  "un reporte funcional/técnico — NO redactar el reporte manualmente con " +
                                  "generate_kb_documentation. Corre asíncrona en el plugin: retorna el estado de " +
                                  "inmediato y los archivos aparecen en web/GxBrain/docs del environment.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["view"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "Qué generar: 'funcional', 'tecnico' o 'ambos' (default)."
                            },
                            ["sketch"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true = diagramas D2 en estilo 'dibujado a mano' (sketch); " +
                                              "false (default) = SVG normal."
                            },
                            ["animate"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true (default) = animación de flujo (líneas animadas) en " +
                                              "Flujos de trabajo/Arquitectura y dependencias; false = líneas fijas."
                            },
                            ["shadow"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true = efecto de sombra en todas las figuras de todos los " +
                                              "diagramas; false (default) = sin sombra."
                            }
                        },
                        Required = new List<string>()
                    }
                });
            }

            // Tools sintéticas del pipeline de fases (Terminal): mismo PhaseOrchestrator que usa el Chat
            // (tarjeta de fases con botones), expuesto acá como texto plano + tool-calls.
            if (_proposePhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ProposePhasesToolName,
                    Description = "Propone un plan de fases para un pedido grande (varios objetos o cambios extensos). " +
                                  "Usala ANTES de tocar nada si el pedido conviene trocearlo: dividí el trabajo en 2 o más fases atómicas. " +
                                  "Devuelve un planId para confirmar con confirm_phases tras la aprobación del usuario.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["phases"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El plan de fases como STRING de un array JSON: [{\"number\":1,\"description\":\"...\",\"objectNames\":[\"Obj1\"],\"scope\":\"...\"}, ...]. Mínimo 2 fases."
                            }
                        },
                        Required = new List<string> { "phases" }
                    }
                });
            }

            if (_confirmPhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ConfirmPhasesToolName,
                    Description = "Confirma e inicia el plan de fases propuesto por propose_phases, tras aprobación explícita del usuario. " +
                                  "Devuelve la fase 1 a ejecutar (usá validate_plan/apply_plan normalmente para las acciones de esa fase).",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["planId"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El planId que devolvió propose_phases."
                            }
                        },
                        Required = new List<string> { "planId" }
                    }
                });
            }

            if (_phaseStatus != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = GetPhaseStatusToolName,
                    Description = "Estado del plan de fases en curso: fase actual, total de fases, alcance y resumen de lo ya aplicado en fases anteriores.",
                    InputSchema = new McpInputSchema { Type = "object", Properties = new Dictionary<string, McpProperty>() }
                });
            }

            if (_abortPhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = AbortPhasesToolName,
                    Description = "Cancela el plan de fases en curso y revierte (rollback) lo ya aplicado en esta corrida.",
                    InputSchema = new McpInputSchema { Type = "object", Properties = new Dictionary<string, McpProperty>() }
                });
            }

            // Tool sintética: entrega el contexto que arma cortex (mismo motor que el Chat).
            if (_promptContext != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ContextToolName,
                    Description = "Contexto GeneXus para una tarea: reglas/leyes de GxBrain, patrones (RAG) y skills del tipo de objeto detectado, contenido actual del objeto en foco y datos de la KB. " +
                                  "LLAMAR PRIMERO antes de crear/modificar objetos o escribir código GeneXus — no escribas código de memoria, basate en lo que devuelve.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["prompt"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El pedido del usuario o lo que vas a hacer (ej: 'modificar el procedure CalcularTotal')."
                            }
                        },
                        Required = new List<string> { "prompt" }
                    }
                });
            }

            definitions.AddRange(_tools.GetToolSchemas().Select(schema => new McpToolDefinition
            {
                Name        = schema.Name,
                Description = schema.Description,
                InputSchema = BuildInputSchema(schema.Parameters)
            }));

            return new McpToolListResult { Tools = definitions };
        }

        private static McpInputSchema BuildInputSchema(IReadOnlyList<ToolParameter> parameters)
        {
            var schema = new McpInputSchema
            {
                Type       = "object",
                Properties = new Dictionary<string, McpProperty>(),
                Required   = new List<string>()
            };

            if (parameters == null) return schema;

            foreach (var p in parameters)
            {
                schema.Properties[p.Name] = new McpProperty
                {
                    Type        = MapJsonSchemaType(p.Type),
                    Description = p.Description,
                    Enum        = p.AllowedValues != null && p.AllowedValues.Count > 0
                                    ? p.AllowedValues
                                    : null
                };
                if (p.Required) schema.Required.Add(p.Name);
            }

            if (schema.Required.Count == 0) schema.Required = null;
            return schema;
        }

        private static string MapJsonSchemaType(string gxType)
        {
            switch (gxType?.ToLowerInvariant())
            {
                case "boolean": return "boolean";
                case "integer": return "integer";
                case "array":   return "array";
                default:        return "string";
            }
        }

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
                    var envelope = _promptContext?.Invoke(promptArg ?? "", "", callerOrigin ?? "terminal");
                    var md = envelope?.Markdown ?? "(contexto no disponible)";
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
                    var planText = _validatePlan(argsJson, callerOrigin) ?? "(sin resultado de validación)";
                    return new McpToolCallResult
                    {
                        Content = new List<McpContent> { new McpContent { Type = "text", Text = planText } },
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

        private static void WriteResponse(HttpListenerContext ctx, McpResponse response)
        {
            WriteJson(ctx, 200, JsonConvert.SerializeObject(response));
        }

        private static void WriteJson(HttpListenerContext ctx, int status, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode      = status;
            ctx.Response.ContentType     = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
            ctx.Response.Close();
        }

        private static int FindFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
