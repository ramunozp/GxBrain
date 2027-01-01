using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Agents;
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
    public partial class McpHttpServer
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
        // (argsJson, origin) → texto. Ver _confirmPhases para el porqué de threadear origin aquí.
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
        // != null = este servidor es el DEDICADO de UNA corrida de agente: toda llamada pasa por AgentWritePolicy
        // con este contexto. null = servidor compartido (chat/terminal): sin política de agente.
        private readonly AgentWriteContext _agentContext;
        private readonly List<string> _allowedTools;
        // Login con GitHub: sin sesión, tools/list y tools/call solo exponen las tools de login.
        private readonly ILoginService _loginService;
        private readonly Func<DateTime> _utcNow;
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

        private readonly ConcurrentDictionary<string, DateTime> _recentRequestIds =
            new ConcurrentDictionary<string, DateTime>();

        private readonly ConcurrentDictionary<string, string> _pendingAsyncPlanResults =
            new ConcurrentDictionary<string, string>();

        private readonly ConcurrentDictionary<string, DateTime> _pendingAsyncPlanTimes =
            new ConcurrentDictionary<string, DateTime>();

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
            Func<string, string> runDocs = null,
            AgentWriteContext agentContext = null,
            List<string> allowedTools = null,
            ILoginService loginService = null,
            Func<DateTime> utcNow = null)
        {
            _utcNow        = utcNow ?? (() => DateTime.UtcNow);
            _loginService  = loginService;  // null = todo bloqueado (LoginGuard falla cerrado)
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
            _agentContext  = agentContext;  // null = sin política de agente (chat/terminal), != null = servidor dedicado de un agente
            _allowedTools  = allowedTools;  // null = todas las tools, != null = solo estas tools (servidor de agente dedicado)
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

                // Configuración y login por terminal (GxBrain.Connect): ver McpHttpServer.SettingsRoutes.cs.
                if (TryHandleTerminalRoute(ctx, method, path))
                    return;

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

                if (request?.Id != null)
                {
                    var requestIdKey = request.Id.ToString();
                    if (_recentRequestIds.TryGetValue(requestIdKey, out var prevAt))
                        // Esperado: cada cliente (chat, agentes, terminal) numera sus requests desde cero.
                        Log.Debug($"[MCP] ID repetido: '{requestIdKey}'. Uso anterior hace {(DateTime.Now - prevAt).TotalSeconds:F0}s.");
                    _recentRequestIds[requestIdKey] = DateTime.Now;
                    CleanupExpiredRequestIds();
                }

                switch (request?.Method)
                {
                    case "initialize":
                        string clientProto = (request.Params as JObject)?["protocolVersion"]?.ToString();
                        result = new McpServerCapabilities
                        {
                            ProtocolVersion = string.IsNullOrWhiteSpace(clientProto) ? "2025-03-26" : clientProto,
                            ServerInfo      = new McpServerInfo { Name = "GxBrain", Version = "3.2" },
                            Capabilities    = new McpCapabilities { Tools = new object() },
                            // Solo para clientes externos: el chat y los agentes ya tienen su propio prompt.
                            Instructions    = McpContextGate.IsExternal(_agentContext != null, ctx.Request.Headers["X-GxBrain-Origin"])
                                                ? McpServerInstructions.Get()
                                                : null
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
                        result = BuildToolList(ctx.Request.Headers["X-GxBrain-Origin"]);
                        break;

                    case "tools/call":
                        // "chat" o "terminal" según el header X-GxBrain-Origin que cada opencode.json
                        // (el del Chat, el de una Terminal conectada) manda en cada request — así se
                        // identifica quién llama sin depender de qué camino de código lo procesó aquí.
                        // Sin header (config vieja / cliente MCP ajeno): null, y cada consumidor decide
                        // su propio fallback (hoy, "terminal" — mismo comportamiento que antes de esto).
                        var callerOrigin = ctx.Request.Headers["X-GxBrain-Origin"];
                        // Diagnóstico temporal: confirmar si opencode realmente reenvía el header
                        // 'headers' del opencode.json en cada tools/call, o si solo lo usa para
                        // casos tipo Authorization. Sacar una vez confirmado.
                        Log.Info($"[MCP-DIAG] tools/call name={(request.Params as JObject)?["name"]} " +
                                 $"X-GxBrain-Origin='{callerOrigin ?? "(ausente)"}' " +
                                 $"headers=[{string.Join(",", ctx.Request.Headers.AllKeys)}]");
                        result = WithToneReminder(HandleToolCall(request.Params, callerOrigin, out error), request.Params, callerOrigin);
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
            // Login obligatorio: sin sesión de GitHub tampoco se entrega el contexto.
            if (!LoginGuard.IsAllowed(_loginService))
            {
                Log.Warn("[Login] /context/prompt bloqueado: no hay sesión de GitHub.");
                WriteJson(ctx, 401, JsonConvert.SerializeObject(new { error = GxBrain.Nexus.Tools.Tools.LoginTools.LoginToolNames.RequiredMessage }));
                return;
            }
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

            var json = envelope?.ToJson() ?? "{}";
            // Mismo aviso y misma instrucción que get_context (solo lectura): va en el campo nuevo readOnlyNotice.
            var notice = TakeContextNoticeSafe();
            if (!string.IsNullOrWhiteSpace(notice))
            {
                try
                {
                    var jo = JObject.Parse(json);
                    jo["readOnlyNotice"] = notice;
                    json = jo.ToString(Newtonsoft.Json.Formatting.None);
                }
                catch (Exception ex) { Log.Warn("[MCP] /context/prompt: no se pudo añadir el aviso de solo lectura: " + ex.Message); }
            }

            WriteJson(ctx, 200, json);
        }

        private string TakeContextNoticeSafe()
        {
            try { return _contextNoticeProvider?.Invoke(); }
            catch (Exception ex) { Log.Warn("[MCP] /context/prompt: el aviso de solo lectura falló: " + ex.Message); return null; }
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

        private void CleanupExpiredRequestIds()
        {
            if (_recentRequestIds.Count <= 200) return;
            var cutoff = DateTime.Now.AddMinutes(-5);
            var expired = _recentRequestIds.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList();
            foreach (var key in expired)
                _recentRequestIds.TryRemove(key, out _);
        }

    }
}
