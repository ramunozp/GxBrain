using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Envía prompts al opencode serve vía HTTP POST.
    // Una instancia por GxBrainCoordinator; reutiliza HttpClient y sesión opencode.
    public sealed class OpenCodeHttpClient : ILlmRunner, IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<OpenCodeHttpClient>();

        private readonly OpenCodeServeRunner _serve;
        private string                       _workingDirectory;
        private readonly HttpClient          _http;
        private readonly object              _sessionLock = new object();
        private readonly string             _serveAuthHeader;

        // GxBrain sessionId → opencode session ID ("ses_...")
        private readonly Dictionary<string, string> _sessionMap =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Sesiones que ya recibieron el contexto estático via noReply (tipo → sesionId)
        // Clave: "{gxSessionId}::{agentType}" para invalidar cuando cambia el tipo de objeto
        private readonly HashSet<string> _staticInjectedSessions =
            new HashSet<string>(StringComparer.Ordinal);

        // Archivo JSON que persiste el mapeo GxBrain session → opencode session para
        // sobrevivir a reinicios del coordinator (mientras el opencode serve siga corriendo).
        private string _sessionMapFile;

        // DIAG: contador de inyecciones noReply por sesión opencode
        // Clave: opencodeSessionId → (cantidad de noReply, chars totales inyectados)
        private readonly Dictionary<string, (int count, long totalChars)> _noReplyStats =
            new Dictionary<string, (int, long)>(StringComparer.Ordinal);

        // DIAG: contador de mensajes PostMessage por sesión opencode
        private readonly Dictionary<string, int> _postMessageCount =
            new Dictionary<string, int>(StringComparer.Ordinal);

        // DIAG: sesión que tuvo respuesta vacía en turno anterior (para reset adaptativo)
        private readonly Dictionary<string, bool> _previousEmptyResponse =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        // Caché de límite de contexto real por modelo (tokens), consultado a opencode serve
        // (GET config/providers) — evita pedirlo de nuevo en cada Run() de la misma sesión de trabajo.
        private readonly Dictionary<string, long> _contextLimitCache =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        // GxBrain sessionId → CancellationTokenSource del Run() en vuelo para esa sesión. Permite que
        // el botón "Detener" del panel corte una llamada al LLM que está corriendo, sin esperar a que
        // el timeout la corte solo — antes la única forma de interrumpir un prompt en curso era cerrar
        // GeneXus. Un Run() nuevo para la misma sesión reemplaza (y dispone) el CTS anterior.
        private readonly Dictionary<string, CancellationTokenSource> _activeRunCts =
            new Dictionary<string, CancellationTokenSource>(StringComparer.Ordinal);

        // Pide cancelar el Run() en vuelo para 'sessionId' (si hay alguno). Best-effort: no hace nada
        // si no hay ninguna llamada activa para esa sesión. Devuelve true si encontró y canceló algo.
        public bool CancelRun(string sessionId)
        {
            var key = sessionId ?? "__default__";
            CancellationTokenSource cts;
            lock (_sessionLock)
            {
                if (!_activeRunCts.TryGetValue(key, out cts))
                {
                    // Antes esto fallaba en silencio (sin log) — un intento de cancelar contra la clave
                    // equivocada (ej. _chatSessionId mientras el Run() activo en verdad estaba registrado
                    // bajo _session.SessionId, el caso de Sentinel corrigiendo) no dejaba ningún rastro en
                    // el log, imposible de diagnosticar. Loguear siempre, hit o miss.
                    Log.Info($"[HttpClient] CancelRun: sin Run() activo para sesión '{key}'.");
                    return false;
                }
            }
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { return false; }
            Log.Info($"[HttpClient] CancelRun solicitado para sesión '{key}'.");
            return true;
        }

        // Máx espera de respuesta del modelo (configurable desde ajustes). El control real lo hace un
        // CancellationToken por request; el Timeout del HttpClient queda infinito para no competir.
        public int TimeoutSeconds { get; set; } = 300;

        public OpenCodeHttpClient(OpenCodeServeRunner serve, string servePassword, string workingDirectory = null)
        {
            _serve            = serve ?? throw new ArgumentNullException(nameof(serve));
            _workingDirectory = workingDirectory;
            _http             = new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
            if (!string.IsNullOrWhiteSpace(workingDirectory))
                _sessionMapFile = Path.Combine(workingDirectory, "opencode_sessions.json");
            if (!string.IsNullOrEmpty(servePassword))
            {
                var creds = Convert.ToBase64String(Encoding.UTF8.GetBytes("gxbrain:" + servePassword));
                _serveAuthHeader = "Basic " + creds;
            }
            LoadSessionMap();
        }

        public void UpdateWorkingDirectory(string path)
        {
            _workingDirectory = path;
            if (!string.IsNullOrWhiteSpace(path))
                _sessionMapFile = Path.Combine(path, "opencode_sessions.json");
            LoadSessionMap();
        }

        public LlmResponse Run(LlmRunOptions options, string promptText)
        {
            if (options   == null) throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(promptText)) throw new ArgumentNullException(nameof(promptText));

            var runSw = System.Diagnostics.Stopwatch.StartNew();
            Log.Info($"[HttpClient] Run. Sesión={options.SessionId} Agente={options.AgentType} Modelo={options.Model}. PromptLen={promptText.Length}.");

            // CancelGroupId permite que Run() con un SessionId único (ej. la sesión descartable de
            // TryRecordLearnedRule) siga siendo cancelable por stopPrompt bajo la sesión GxBrain real.
            var runCtsKey = options.CancelGroupId ?? options.SessionId ?? "__default__";
            var runCts = new CancellationTokenSource();
            lock (_sessionLock)
            {
                if (_activeRunCts.TryGetValue(runCtsKey, out var stale))
                    try { stale.Dispose(); } catch { /* best-effort */ }
                _activeRunCts[runCtsKey] = runCts;
            }

            try
            {
                // 1. Garantizar que el serve está corriendo (lazy start)
                _serve.EnsureRunning(_workingDirectory);
                Log.Info($"[HttpClient] Run: ensureRunning T+{runSw.ElapsedMilliseconds}ms");

                // 2. Obtener o crear sesión opencode para esta sesión GxBrain
                var opencodeSessionId = GetOrCreateSession(options, runCts.Token);
                Log.Info($"[HttpClient] Run: getOrCreateSession={opencodeSessionId} T+{runSw.ElapsedMilliseconds}ms");

                // 2b. Reset adaptativo: si la sesión excedió el límite de noReply o tuvo respuesta vacía
                var gxSessionKey = options.SessionId ?? "__default__";
                lock (_sessionLock)
                {
                    long noReplyLimit = GetNoReplyLimit(options.Model);
                    bool needReset = false;
                    if (_noReplyStats.TryGetValue(opencodeSessionId, out var nrStats) && nrStats.totalChars >= noReplyLimit)
                    {
                        Log.Warn($"[HttpClient] Sesión '{opencodeSessionId}' acumuló {nrStats.totalChars} chars noReply (límite {noReplyLimit} para {options.Model}). Reseteando.");
                        needReset = true;
                    }
                    if (_previousEmptyResponse.TryGetValue(opencodeSessionId, out var wasEmpty) && wasEmpty)
                    {
                        Log.Warn($"[HttpClient] Sesión '{opencodeSessionId}' tuvo respuesta vacía en turno anterior. Reseteando por seguridad.");
                        needReset = true;
                    }
                    if (needReset)
                    {
                        _sessionMap.Remove(gxSessionKey);
                        _staticInjectedSessions.RemoveWhere(k => k.StartsWith(gxSessionKey + "::", StringComparison.Ordinal));
                        _noReplyStats.Remove(opencodeSessionId);
                        _postMessageCount.Remove(opencodeSessionId);
                        _previousEmptyResponse.Remove(opencodeSessionId);
                        opencodeSessionId = GetOrCreateSession(options, runCts.Token);
                        Log.Warn($"[HttpClient] Nueva sesión opencode creada tras reset: {opencodeSessionId}.");
                    }
                }

// 3. Inyectar contexto estático (una sola vez por sesión+agentType via noReply)
                if (!string.IsNullOrWhiteSpace(options.StaticContext))
                {
                    var staticKey = (options.SessionId ?? "__default__") + "::" + (options.AgentType ?? "build");
                    bool needsStaticInject;
                    lock (_sessionLock) { needsStaticInject = _staticInjectedSessions.Add(staticKey); }
                    if (needsStaticInject)
                    {
                        var maxStaticContextChars = GetContextInjectionCharBudget(options.Model);
                        var staticContext = options.StaticContext;
                        if (staticContext.Length > maxStaticContextChars)
                        {
                            staticContext = staticContext.Substring(0, (int)maxStaticContextChars);
                            Log.Warn($"[HttpClient] StaticContext truncado de {options.StaticContext.Length} a {maxStaticContextChars} chars.");
                        }
                        Log.Info("[HttpClient] Inyectando contexto ESTÁTICO via noReply. Key=" + staticKey + " Len=" + staticContext.Length);
                        SendNoReply(opencodeSessionId, staticContext, options.Model, runCts.Token);
                        Log.Info($"[HttpClient] Run: staticContextInject T+{runSw.ElapsedMilliseconds}ms");
                    }
                }

                // 4. Inyectar contexto dinámico (por prompt via noReply)
                if (!string.IsNullOrWhiteSpace(options.DynamicContext))
                {
                    var maxDynamicContextChars = GetContextInjectionCharBudget(options.Model);
                    var dynamicContext = options.DynamicContext;
                    if (dynamicContext.Length > maxDynamicContextChars)
                    {
                        var truncated = dynamicContext.Substring(0, (int)maxDynamicContextChars);
                        Log.Warn($"[HttpClient] DynamicContext truncado de {dynamicContext.Length} a {maxDynamicContextChars} chars para evitar timeout.");
                        dynamicContext = truncated;
                    }
                    var ctxPreview = dynamicContext.Length > 500
                        ? dynamicContext.Substring(0, 500) + "..."
                        : dynamicContext;
                    Log.Info("[HttpClient] Inyectando contexto DINÁMICO via noReply. Len=" + dynamicContext.Length + " Preview=" + ctxPreview);
                    SendNoReply(opencodeSessionId, dynamicContext, options.Model, runCts.Token);
                    Log.Info($"[HttpClient] Run: dynamicContextInject T+{runSw.ElapsedMilliseconds}ms");
                }
                else if (!string.IsNullOrWhiteSpace(options.ContextFilePath))
                {
                    var fileContext = ReadContextFile(options.ContextFilePath);
                    if (!string.IsNullOrWhiteSpace(fileContext))
                    {
                        var maxContextChars = GetContextInjectionCharBudget(options.Model);
                        if (fileContext.Length > maxContextChars)
                        {
                            fileContext = fileContext.Substring(0, (int)maxContextChars);
                            Log.Warn($"[HttpClient] ContextFile truncado de {fileContext.Length} a {maxContextChars} chars.");
                        }
                        Log.Info("[HttpClient] Inyectando contexto desde archivo (fallback) via noReply. Len=" + fileContext.Length);
                        SendNoReply(opencodeSessionId, fileContext, options.Model, runCts.Token);
                        Log.Info($"[HttpClient] Run: fileContextInject T+{runSw.ElapsedMilliseconds}ms");
                    }
                }

                // 4b. Anti-loop: prompts cortos (aprobación "si"/"ok"/"yes") → forzar acción concreta.
                var trimmedPrompt = promptText?.Trim();
                if (!string.IsNullOrEmpty(trimmedPrompt) && trimmedPrompt.Length <= 15)
                {
                    var antiLoop = "[ANTI-LOOP — prioridad máxima] " +
                        "El usuario dijo \"" + trimmedPrompt + "\" (APROBACIÓN). " +
                        "Si hay un planId en el historial de esta conversación: " +
                        "respondé con la acción correspondiente para aplicar ESE plan YA. " +
                        "Si NO hay planId: validá el plan completo AHORA (sin re-preguntar). " +
                        "PROHIBIDO responder con actions:[] vacío. PROHIBIDO re-preguntar si quiere el plan. " +
                        "PROHIBIDO recapitular la solicitud. El usuario YA aprobó. ACTUÁ.";
                    Log.Info("[HttpClient] Inyectando instrucción anti-loop (prompt corto: '" + trimmedPrompt + "').");
                    SendNoReply(opencodeSessionId, antiLoop, options.Model, runCts.Token);
                }

                // 5. POST /session/{id}/message — bloqueante, solo el prompt del usuario.
                //    Si la sesión expiró (serve reiniciado por cambio de API key, etc.), recrea y reintenta.
                // DIAG: estimar historial total de la sesión antes del envío
                EstimateSessionHistory(opencodeSessionId, options.DynamicContext?.Length ?? 0,
                    options.StaticContext?.Length ?? 0, promptText.Length);
                Log.Info($"[HttpClient] Run: prePostMessage T+{runSw.ElapsedMilliseconds}ms");
                var responseJson = PostMessageWithRetry(opencodeSessionId, options, promptText, runCts.Token);
                Log.Info($"[HttpClient] Run: postMessageDone respLen={responseJson?.Length ?? 0} T+{runSw.ElapsedMilliseconds}ms");

                // 6. Parsear respuesta
                var llmResponse = ParseResponse(responseJson);
                Log.Info($"[HttpClient] Respuesta parseada. Acciones={llmResponse.Actions?.Count ?? 0}. ExplanationLen={llmResponse.Explanation?.Length ?? 0}. T+{runSw.ElapsedMilliseconds}ms");

                // 7. DIAG: trackear respuesta vacía para reset adaptativo en próximo turno
                lock (_sessionLock)
                {
                    bool hasActions = llmResponse.Actions != null && llmResponse.Actions.Count > 0;
                    _previousEmptyResponse[opencodeSessionId] = !hasActions;
                }

                return llmResponse;
            }
            catch (OperationCanceledException)
            {
                Log.Info($"[HttpClient] Run cancelado por el usuario. T+{runSw.ElapsedMilliseconds}ms");
                throw;
            }
            catch (Exception ex)
            {
                Log.Error($"[HttpClient] Error en Run. T+{runSw.ElapsedMilliseconds}ms", ex);
                throw;
            }
            finally
            {
                lock (_sessionLock)
                {
                    if (_activeRunCts.TryGetValue(runCtsKey, out var cur) && ReferenceEquals(cur, runCts))
                        _activeRunCts.Remove(runCtsKey);
                }
                runCts.Dispose();
            }
        }

        // ── Gestión de sesión ─────────────────────────────────────────────────

        private string GetOrCreateSession(LlmRunOptions options, CancellationToken externalToken)
        {
            var gxSessionId = options.SessionId ?? "__default__";

            lock (_sessionLock)
            {
                if (_sessionMap.TryGetValue(gxSessionId, out var existing))
                {
                    Log.Info($"[HttpClient] Reutilizando sesión opencode '{existing}' para GxSession={gxSessionId}.");
                    return existing;
                }
            }

            var newId = CreateOpenCodeSession(options, externalToken);

            lock (_sessionLock)
            {
                _sessionMap[gxSessionId] = newId;
            }

            SaveSessionMap();

            return newId;
        }

        private string CreateOpenCodeSession(LlmRunOptions options, CancellationToken externalToken)
        {
            // opencode ≥1.16 no acepta 'model' en POST /session — solo 'agent'
            var body = new JObject();
            if (!string.IsNullOrWhiteSpace(options.AgentType))
                body["agent"] = options.AgentType;

            var url  = $"{_serve.ServeUrl}session";
            var json = PostJson(url, body.ToString(Formatting.None), externalToken);

            var obj = JObject.Parse(json);
            var id  = obj["id"]?.ToString();
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException($"opencode no retornó session ID. Respuesta: {json}");

            Log.Info($"[HttpClient] Sesión opencode creada: '{id}'.");
            return id;
        }

        // ── Envío de mensaje ──────────────────────────────────────────────────

        // Inyecta contexto como UserMessage silencioso (sin respuesta del LLM).
        private void SendNoReply(string opencodeSessionId, string content, string model, CancellationToken externalToken)
        {
            var (providerID, modelID) = SplitModel(model);

            // DIAG: trackear estadísticas de inyección por sesión
            lock (_sessionLock)
            {
                if (_noReplyStats.TryGetValue(opencodeSessionId, out var cur))
                    _noReplyStats[opencodeSessionId] = (cur.count + 1, cur.totalChars + content.Length);
                else
                    _noReplyStats[opencodeSessionId] = (1, content.Length);
                var stats = _noReplyStats[opencodeSessionId];
                Log.Warn($"[DIAG] noReply #{stats.count} a sesión '{opencodeSessionId}': " +
                         $"{content.Length} chars. Total acumulado en noReply: ~{stats.totalChars} chars " +
                         $"({stats.totalChars / 4} tokens aprox).");
            }

            var body = new JObject
            {
                ["noReply"] = true,
                ["model"]   = new JObject { ["providerID"] = providerID, ["modelID"] = modelID },
                ["parts"]   = new JArray { new JObject { ["type"] = "text", ["text"] = content } }
            };
            var url = $"{_serve.ServeUrl}session/{opencodeSessionId}/message";
            PostJson(url, body.ToString(Formatting.None), externalToken);
        }

        private string PostMessage(string opencodeSessionId, LlmRunOptions options, string promptText,
            CancellationToken externalToken)
        {
            var (providerID, modelID) = SplitModel(options.Model);

            var body = new JObject
            {
                ["model"] = new JObject
                {
                    ["providerID"] = providerID,
                    ["modelID"]    = modelID
                },
                ["parts"] = new JArray
                {
                    new JObject { ["type"] = "text", ["text"] = promptText }
                }
            };
            if (!string.IsNullOrWhiteSpace(options.AgentType))
                body["agent"] = options.AgentType;

            var url      = $"{_serve.ServeUrl}session/{opencodeSessionId}/message";
            var bodyJson = body.ToString(Formatting.None);
            Log.Info("[HTTPCLIENT:PostMessage] INICIO. URL=" + url +
                     " Model=" + providerID + "/" + modelID +
                     " Agent=" + options.AgentType +
                     " PromptLen=" + promptText.Length);
            // Diagnóstico: antes solo quedaba el largo (PromptLen), nunca el contenido real — ante un
            // cuelgue no había forma de confirmar qué se mandó de verdad sin reconstruirlo a mano contra
            // el código. Logueamos el texto completo del prompt (no el JSON armado, para no repetir el
            // wrapper) siempre que se llama a /message, así queda la prueba exacta en el log de GxBrain.
            Log.Info("[HTTPCLIENT:PostMessage] Prompt completo enviado:\n" + promptText);

            return PostJson(url, bodyJson, externalToken);
        }

        // DIAG: estima el historial total acumulado de la sesión opencode
        private void EstimateSessionHistory(string opencodeSessionId, int dynamicCtxLen,
            int staticCtxLen, int promptLen)
        {
            long totalEstimated = promptLen; // prompt actual

            // noReply acumulados
            lock (_sessionLock)
            {
                if (_noReplyStats.TryGetValue(opencodeSessionId, out var norep))
                {
                    totalEstimated += norep.totalChars;
                    Log.Warn($"[DIAG] Sesión '{opencodeSessionId}': {norep.count} noReply inyectados " +
                             $"({norep.totalChars} chars totales)." +
                             $" StaticCtx={staticCtxLen} DynamicCtx={dynamicCtxLen}" +
                             $" Prompt={promptLen}.");
                }
                else
                {
                    Log.Warn($"[DIAG] Sesión '{opencodeSessionId}': primera inyección. " +
                             $"StaticCtx={staticCtxLen} DynamicCtx={dynamicCtxLen}" +
                             $" Prompt={promptLen}.");
                }

                if (_postMessageCount.TryGetValue(opencodeSessionId, out var pmCount))
                    _postMessageCount[opencodeSessionId] = pmCount + 1;
                else
                    _postMessageCount[opencodeSessionId] = 1;
                int turno = _postMessageCount[opencodeSessionId];

                // Historial estimado = noReply acumulado + (turnos anteriores * prompt_respuesta_promedio)
                // Aproximadamente cada turno previo pudo haber agregado ~2-5K de tool results + respuesta
                long estimadoPrevios = (turno - 1) * 5000; // estimación conservadora
                totalEstimated += estimadoPrevios;

                long estimadoTokens = totalEstimated / 4; // ~4 chars por token
                Log.Warn($"[DIAG] HISTORIAL ESTIMADO sesión '{opencodeSessionId}':" +
                         $" turno #{turno}," +
                         $" ~{totalEstimated} chars," +
                         $" ~{estimadoTokens} tokens." +
                         $" Límite típico modelo free: 8K-32K tokens." +
                         $" {(estimadoTokens > 32000 ? "*** EXCEDE LÍMITE TÍPICO ***" : "Dentro de rango")}");
            }
        }

        // Envía el mensaje y reintenta UNA vez si la sesión opencode no existe (serve reiniciado).
        private string PostMessageWithRetry(string opencodeSessionId, LlmRunOptions options, string promptText,
            CancellationToken externalToken)
        {
            try
            {
                return PostMessage(opencodeSessionId, options, promptText, externalToken);
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
            {
                Log.Warn($"[HttpClient] Sesión opencode '{opencodeSessionId}' no encontrada (serve reiniciado?). Invalidando y recreando...");
                InvalidateSession(options.SessionId);
                var newId = GetOrCreateSession(options, externalToken);
                Log.Info($"[HttpClient] Reintentando con nueva sesión opencode '{newId}'.");
                return PostMessage(newId, options, promptText, externalToken);
            }
        }

        // ── HTTP helper ───────────────────────────────────────────────────────

        private async Task<string> PostJsonAsync(string url, string jsonBody, CancellationToken externalToken)
        {
            const int maxRetries = 3;
            var delay = TimeSpan.FromSeconds(1);
            int firstAttemptTimeoutSec = TimeoutSeconds > 0 ? TimeoutSeconds : 120;
            // Modelos free/flash: cuando responden, lo hacen en milisegundos (verificado en logs:
            // respuestas exitosas en 8-18ms). Si el primer intento agota el timeout completo, es
            // porque el proveedor colgó la conexión sin devolver nada (rate-limit silencioso de
            // tier gratuito) — no porque el modelo esté "pensando". Reintentar con el mismo timeout
            // completo triplicaría la espera sin motivo; los reintentos usan un timeout reducido.
            int retryTimeoutSec = Math.Min(firstAttemptTimeoutSec, 90);

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                int timeoutSec = attempt == 1 ? firstAttemptTimeoutSec : retryTimeoutSec;
                var attemptSw = System.Diagnostics.Stopwatch.StartNew();
                HttpResponseMessage response = null;
                using (var timeoutCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec)))
                using (var cts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, externalToken))
                {
                    try
                    {
                        var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
                        if (!string.IsNullOrEmpty(_serveAuthHeader))
                            request.Headers.Authorization = System.Net.Http.Headers.AuthenticationHeaderValue.Parse(_serveAuthHeader);
                        Log.Info($"[HttpClient:PostJson] intento={attempt}/{maxRetries} url={url} bodyLen={jsonBody.Length} timeout={timeoutSec}s");
                        var sendSw = System.Diagnostics.Stopwatch.StartNew();

                        response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        long sendMs = sendSw.ElapsedMilliseconds;

                        if (!response.IsSuccessStatusCode)
                        {
                            var errorBody = await response.Content.ReadAsStringAsync();
                            var statusCode = (int)response.StatusCode;
                            if (statusCode >= 500 && attempt < maxRetries)
                            {
                                Log.Warn($"[HttpClient] Error {statusCode} en intento {attempt}/{maxRetries}. Reintentando en {delay.TotalSeconds}s...");
                                await Task.Delay(delay);
                                delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
                                continue;
                            }
                            throw new InvalidOperationException($"opencode serve respondió {(int)response.StatusCode}: {errorBody}");
                        }

                        // Streaming response with progressive timeout and heartbeat.
                        // En .NET Framework 4.8 el CancellationToken pasado a stream.ReadAsync NO aborta
                        // una lectura de socket ya en curso (limitación conocida del HttpClient clásico):
                        // si opencode serve deja la conexión abierta sin mandar más bytes ni cerrarla
                        // (ej. abortó su propia llamada al LLM pero no cerró el stream hacia GxBrain), el
                        // ReadAsync queda colgado para siempre aunque el timeout ya haya expirado — bug
                        // real, reproducido: el log no mostraba "Timeout en intento" pese a superar por
                        // varios minutos el ChatTimeoutSeconds configurado. Registrar el Dispose() del
                        // response contra el token sí corta el socket y libera el ReadAsync bloqueado.
                        using (cts.Token.Register(() => { try { response?.Dispose(); } catch { } }))
                        {
                            var body = await ReadStreamWithProgressiveTimeout(response, cts.Token, attemptSw, timeoutSec);
                            long totalMs = attemptSw.ElapsedMilliseconds;
                            Log.Info($"[HttpClient:PostJson] intento={attempt} status={(int)response.StatusCode} sendMs={sendMs} totalMs={totalMs} respLen={body?.Length ?? 0} respPreview={TruncateResponse(body, 300)}");

                            return body;
                        }
                    }
                    catch (Exception ex) when (cts.IsCancellationRequested &&
                        (ex is OperationCanceledException || ex is ObjectDisposedException || ex is IOException || ex is HttpRequestException))
                    {
                        // Cancelación real del usuario (botón "Detener") — no es un timeout, no hay nada
                        // que reintentar. Distinto del timeoutCts: ese sí reintenta con backoff, esto corta
                        // todo de una para que el panel quede libre de inmediato.
                        if (externalToken.IsCancellationRequested)
                        {
                            Log.Info($"[HttpClient] Cancelado por el usuario en intento={attempt}/{maxRetries} (Elapsed={attemptSw.ElapsedMilliseconds}ms).");
                            throw new OperationCanceledException("Operación cancelada por el usuario.", externalToken);
                        }

                        long elapsedMs = attemptSw.ElapsedMilliseconds;
                        string respInfo = "(response nula)";
                        try
                        {
                            if (response != null)
                            {
                                var contentLen = response.Content?.Headers?.ContentLength;
                                respInfo = $"HTTP {(int)response.StatusCode}" +
                                    $" Content-Length={contentLen?.ToString() ?? "(chunked/unknown)"}" +
                                    $" Content-Type={response.Content?.Headers?.ContentType?.ToString() ?? "(none)"}";
                            }
                        }
                        catch { /* best-effort */ }
                        if (attempt < maxRetries)
                        {
                            Log.Warn($"[HttpClient] Timeout en intento={attempt}/{maxRetries}. " +
                                     $"Elapsed={elapsedMs}ms timeout={timeoutSec}s. " +
                                     $"BodyLen={jsonBody.Length}. " +
                                     $"RespInfo={respInfo}. " +
                                     $"Reintentando en {delay.TotalSeconds}s con timeout={retryTimeoutSec}s...");
                            await Task.Delay(delay);
                            delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
                        }
                        else
                        {
                            Log.Warn($"[HttpClient] Timeout en intento={attempt}/{maxRetries} (final). " +
                                     $"Elapsed={elapsedMs}ms timeout={timeoutSec}s. " +
                                     $"BodyLen={jsonBody.Length}. " +
                                     $"RespInfo={respInfo}. " +
                                     $"Se agotaron los reintentos.");
                            var tex2 = new TimeoutException($"El modelo no respondió tras {maxRetries} intentos ({firstAttemptTimeoutSec}s + {maxRetries - 1}x{retryTimeoutSec}s).");
                            tex2.Data["TimeoutSeconds"] = timeoutSec;
                            throw tex2;
                        }
                    }
                    catch (HttpRequestException ex) when (attempt < maxRetries)
                    {
                        Log.Warn($"[HttpClient] Error de conexión en intento {attempt}/{maxRetries}: {ex.Message}. Reintentando en {delay.TotalSeconds}s...");
                        await Task.Delay(delay);
                        delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
                    }
                }
            }

            throw new InvalidOperationException($"opencode serve falló después de {maxRetries} intentos.");
        }

        private async Task<string> ReadStreamWithProgressiveTimeout(HttpResponseMessage response, CancellationToken cancellationToken, System.Diagnostics.Stopwatch attemptSw, int baseTimeoutSec)
        {
            const int heartbeatIntervalSec = 30;
            int nextHeartbeatSec = heartbeatIntervalSec;
            var buffer = new StringBuilder();
            var stream = await response.Content.ReadAsStreamAsync();
            byte[] rawChunk = new byte[4096];
            int bytesRead;

            // Decoder con estado (no Encoding.UTF8.GetString por chunk): un carácter multibyte
            // (ó = 0xC3 0xB3) partido justo en el borde de dos lecturas de 4096 bytes se decodificaba
            // mal a cada lado por separado — mojibake tipo "Ã³". El Decoder retiene los bytes
            // incompletos de un chunk y los completa con el siguiente.
            var utf8Decoder = Encoding.UTF8.GetDecoder();
            char[] charBuf = new char[rawChunk.Length];

            // Usar stream.ReadAsync con CancellationToken para que el timeout de settings
            // corte la lectura aunque el modelo haya enviado headers pero no datos.
            while ((bytesRead = await stream.ReadAsync(rawChunk, 0, rawChunk.Length, cancellationToken)) > 0)
            {
                int charCount = utf8Decoder.GetChars(rawChunk, 0, bytesRead, charBuf, 0);
                buffer.Append(charBuf, 0, charCount);
                int elapsedSec = (int)(attemptSw.ElapsedMilliseconds / 1000);

                if (elapsedSec >= nextHeartbeatSec)
                {
                    long lastChunkEnd = Math.Max(0, buffer.Length - 200);
                    string tail = buffer.Length > 200
                        ? buffer.ToString((int)lastChunkEnd, 200)
                        : buffer.ToString();
                    Log.Info($"[HttpClient:Stream] Heartbeat: {elapsedSec}s/{baseTimeoutSec}s, " +
                             $"chars={buffer.Length}, " +
                             $"último chunk: [{tail.Trim()}]");
                    nextHeartbeatSec += heartbeatIntervalSec;
                }
            }

            return buffer.ToString();
        }

        private static string TruncateResponse(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "(empty)";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "...";
        }

        private string PostJson(string url, string jsonBody, CancellationToken externalToken)
        {
            return PostJsonAsync(url, jsonBody, externalToken).GetAwaiter().GetResult();
        }

        // GET simple (sin retry/streaming): usado para consultas de metadata locales a opencode
        // serve (ej. config/providers), que responden rápido al estar en localhost.
        private async Task<string> GetJsonAsync(string url)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (!string.IsNullOrEmpty(_serveAuthHeader))
                    request.Headers.Authorization = System.Net.Http.Headers.AuthenticationHeaderValue.Parse(_serveAuthHeader);
                var response = await _http.SendAsync(request, cts.Token);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"opencode serve respondió {(int)response.StatusCode}: {body}");
                return body;
            }
        }

        private string GetJson(string url)
        {
            return GetJsonAsync(url).GetAwaiter().GetResult();
        }

        // ── Parseo de respuesta ───────────────────────────────────────────────

        private static LlmResponse ParseResponse(string json)
        {
            Log.Info("[HTTPCLIENT:ParseResponse] JSON entrada (" + (json?.Length ?? 0) + " chars): " + json);
            if (string.IsNullOrWhiteSpace(json))
                return Empty("opencode no retornó contenido.");

            JObject obj;
            try { obj = JObject.Parse(json); }
            catch (Exception ex)
            {
                Log.Warn($"[HTTPCLIENT:ParseResponse] Respuesta no es JSON válido ({ex.Message}): " + json);
                return Empty("Respuesta no es JSON válido.");
            }

            // Extraer token usage antes de parsear partes (si opencode lo incluye)
            int     tokensIn  = 0;
            int     tokensOut = 0;
            decimal costUsd   = 0m;
            var usage = obj["usage"];
            if (usage != null)
            {
                tokensIn  = ReadIntAny(usage, "inputTokens", "input_tokens", "prompt_tokens", "promptTokens");
                tokensOut = ReadIntAny(usage, "outputTokens", "output_tokens", "completion_tokens", "completionTokens");
                costUsd   = ReadDecimalAny(usage, "cost", "cost_usd", "costUsd", "totalCost", "total_cost");
            }
            // fallback: algunos opencode sueltan usage a nivel raíz
            if (tokensIn == 0 && tokensOut == 0)
            {
                tokensIn  = ReadIntAny(obj, "inputTokens", "input_tokens", "prompt_tokens");
                tokensOut = ReadIntAny(obj, "outputTokens", "output_tokens", "completion_tokens");
                if (costUsd == 0m)
                    costUsd = ReadDecimalAny(obj, "cost", "cost_usd", "costUsd");
            }
            // fallback: structure nueva opencode (info.tokens.input / info.tokens.output)
            if (tokensIn == 0 && tokensOut == 0)
            {
                var infoTokens = obj["info"]?["tokens"];
                if (infoTokens != null)
                {
                    tokensIn  = ReadIntAny(infoTokens, "input");
                    tokensOut = ReadIntAny(infoTokens, "output");
                }
                if (costUsd == 0m)
                    costUsd = ReadDecimalAny(obj["info"], "cost", "cost_usd", "costUsd", "totalCost");
            }

            var parts   = obj["parts"] as JArray ?? new JArray();
            var textSb  = new StringBuilder();
            var actions = new List<ToolCallEntry>();

            foreach (var part in parts)
            {
                var type = part["type"]?.ToString();
                if (type == "text")
                {
                    var text = part["text"]?.ToString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        text = text.Replace("<system-reminder>", "").Replace("</system-reminder>", "");
                        textSb.Append(text);
                    }
                }
                else if (type == "tool-use" || type == "tool_use")
                {
                    var toolName = part["name"]?.ToString();
                    if (!string.IsNullOrEmpty(toolName))
                    {
                        var input = part["input"] as JObject;
                        var parameters = input?.ToObject<Dictionary<string, object>>()
                                         ?? new Dictionary<string, object>();
                        actions.Add(new ToolCallEntry { Tool = toolName, Parameters = parameters });
                        Log.Info("[HTTPCLIENT:ParseResponse] tool-use nativo detectado: " + toolName);
                    }
                }
            }

            var accumulated = textSb.ToString().Trim();
            Log.Info("[HTTPCLIENT:ParseResponse] Texto acumulado (" + accumulated.Length + " chars): " + accumulated);

            if (!string.IsNullOrEmpty(accumulated))
            {
                var jsonBlock = ExtractJsonBlock(accumulated, out var restAfterJson);
                if (jsonBlock != null)
                    jsonBlock = SanitizeJsonStringValues(CollapseStringConcatenation(jsonBlock));
                Log.Info("[HTTPCLIENT:ParseResponse] JsonBlock extraído: " + (jsonBlock != null ? jsonBlock : "(null)"));
                if (jsonBlock != null)
                {
                    try
                    {
                        var parsed = JsonConvert.DeserializeObject<LlmResponse>(jsonBlock);
                        if (parsed?.Explanation != null)
                        {
                            if ((parsed.Actions == null || parsed.Actions.Count == 0)
                                && !string.IsNullOrEmpty(parsed.Explanation))
                            {
                                var rescued = ExtractActionsFromText(parsed.Explanation);
                                if (rescued.Count > 0)
                                {
                                    Log.Warn("[HTTPCLIENT:ParseResponse] Actions extraídas de Explanation: " + rescued.Count + " acción(es). LLM no siguió el formato.");
                                    parsed.Actions = rescued;
                                }
                            }

                            if ((parsed.Actions == null || parsed.Actions.Count == 0)
                                && !string.IsNullOrWhiteSpace(restAfterJson))
                            {
                                var rest = restAfterJson.Trim();
                                if (rest.Length > 10)
                                {
                                    Log.Info("[HTTPCLIENT:ParseResponse] Markdown post-JSON detectado (" + rest.Length + " chars). Concatenando a explanation.");
                                    parsed.Explanation += "\n\n" + rest;
                                }
                            }

                            Log.Info("[HTTPCLIENT:ParseResponse] Respuesta parseada como LlmResponse JSON. Actions=" + (parsed.Actions?.Count ?? 0));
                            parsed.TokensIn  = tokensIn;
                            parsed.TokensOut = tokensOut;
                            parsed.CostUsd   = costUsd;

                            // Normalizar prefijo MCP en la puerta de entrada.
                            if (parsed.Actions != null)
                                foreach (var a in parsed.Actions)
                                    a.Tool = ToolNameNormalizer.Normalize(a.Tool);

                            parsed.Explanation    = FilterSystemReminder(parsed.Explanation);
                            parsed.Warning        = FilterSystemReminder(parsed.Warning);
                            parsed.NeedsKnowledge = FilterSystemReminder(parsed.NeedsKnowledge);

                            return parsed;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("[HTTPCLIENT:ParseResponse] No era LlmResponse JSON: " + ex.Message);
                        // Salvataje tolerante a mayúsculas/minúsculas (explanation/Explanation, actions/Actions).
                        if (TrySalvageEnvelope(jsonBlock, tokensIn, tokensOut, costUsd, out var salvaged))
                            return salvaged;
                    }
                }
            }
            // Detectar formato XML de tool call (nativos que opencode no tradujo)
            var xmlActions = ExtractXmlToolCalls(accumulated);
            if (xmlActions.Count > 0)
            {
                Log.Warn("[HTTPCLIENT:ParseResponse] Formato XML de tool call detectado. " + xmlActions.Count + " acción(es) extraídas.");
                foreach (var a in xmlActions)
                    a.Tool = ToolNameNormalizer.Normalize(a.Tool);
                return new LlmResponse
                {
                    Explanation = "Ejecutando con GxTools...",
                    Actions     = xmlActions,
                    TokensIn    = tokensIn,
                    TokensOut   = tokensOut,
                    CostUsd     = costUsd
                };
            }

            // Último intento: si el texto ES un envelope JSON (cualquier casing: explanation/Explanation),
            // extraer la explicación para NO mostrar ni guardar el JSON crudo en el chat.
            if (TrySalvageEnvelope(SanitizeJsonStringValues(CollapseStringConcatenation(accumulated)), tokensIn, tokensOut, costUsd, out var lastSalv))
                return lastSalv;

            Log.Warn("[HTTPCLIENT:ParseResponse] Texto no contiene JSON estructurado. Retornando como Explanation plana.");

            return new LlmResponse
            {
                Explanation = accumulated.Length > 0 ? accumulated : "Sin respuesta del LLM.",
                Actions     = actions,
                TokensIn    = tokensIn,
                TokensOut   = tokensOut,
                CostUsd     = costUsd
            };
        }

        // Extrae explanation/actions de un envelope JSON tolerando el casing de las claves
        // (explanation/Explanation, actions/Actions, tool/Tool, parameters/Parameters). Evita que el
        // Chat muestre/guarde el JSON crudo cuando el LLM no respeta el formato exacto.
        private static bool TrySalvageEnvelope(string jsonText, int tokensIn, int tokensOut, decimal costUsd, out LlmResponse result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(jsonText)) return false;
            JObject jo;
            try { jo = JObject.Parse(jsonText); }
            catch
            {
                var sanitized = SanitizeJsonStringValues(jsonText);
                if (sanitized != jsonText)
                {
                    try { jo = JObject.Parse(sanitized); }
                    catch { return false; }
                }
                else return false;
            }

            var expl = GetPropCI(jo, "explanation");
            if (string.IsNullOrWhiteSpace(expl)) return false;

            var actions = new List<ToolCallEntry>();
            var actTok  = GetTokenCI(jo, "actions");
            if (actTok is JArray arr)
            {
                foreach (var it in arr)
                {
                    if (!(it is JObject ao)) continue;
                    var tool = GetPropCI(ao, "tool");
                    if (string.IsNullOrWhiteSpace(tool)) continue;
                    var pars = GetTokenCI(ao, "parameters") as JObject;
                    actions.Add(new ToolCallEntry
                    {
                        Tool       = ToolNameNormalizer.Normalize(tool),
                        Parameters = pars?.ToObject<Dictionary<string, object>>() ?? new Dictionary<string, object>()
                    });
                }
            }

            result = new LlmResponse
            {
                Explanation = FilterSystemReminder(expl),
                Actions     = actions,
                TokensIn    = tokensIn,
                TokensOut   = tokensOut,
                CostUsd     = costUsd
            };
            Log.Info("[HTTPCLIENT:ParseResponse] Envelope salvado (casing tolerante). Actions=" + actions.Count);
            return true;
        }

        private static JToken GetTokenCI(JObject jo, string name)
        {
            foreach (var p in jo.Properties())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    return p.Value;
            return null;
        }

        private static string GetPropCI(JObject jo, string name)
        {
            var t = GetTokenCI(jo, name);
            return (t != null && t.Type != JTokenType.Null) ? t.ToString() : null;
        }

        // Extrae ToolCallEntry desde texto libre (cuando el LLM pone las actions en Explanation).
        private static List<ToolCallEntry> ExtractActionsFromText(string text)
        {
            var result = new List<ToolCallEntry>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            var pos = 0;
            while (true)
            {
                var codeStart = text.IndexOf("```json", pos, StringComparison.OrdinalIgnoreCase);
                if (codeStart < 0) break;

                var lineStart = text.IndexOf('\n', codeStart);
                if (lineStart < 0) break;
                lineStart++;

                var codeEnd = text.IndexOf("```", lineStart, StringComparison.Ordinal);
                if (codeEnd <= lineStart) { pos = codeStart + 7; continue; }

                var block = text.Substring(lineStart, codeEnd - lineStart).Trim();
                pos = codeEnd + 3;

                TryParseToolCallBlock(block, result);
            }

            if (result.Count == 0)
            {
                var directStart = text.IndexOf("{", StringComparison.Ordinal);
                if (directStart >= 0)
                    TryParseToolCallBlock(text.Substring(directStart), result);
            }

            return result;
        }

        private static void TryParseToolCallBlock(string block, List<ToolCallEntry> result)
        {
            if (string.IsNullOrWhiteSpace(block)) return;
            try
            {
                if (block.TrimStart().StartsWith("["))
                {
                    var arr = JsonConvert.DeserializeObject<List<ToolCallEntry>>(block);
                    if (arr != null) result.AddRange(arr);
                }
                else
                {
                    var single = JsonConvert.DeserializeObject<ToolCallEntry>(block);
                    if (single?.Tool != null) result.Add(single);
                }
            }
            catch { /* bloque no es un ToolCallEntry válido */ }
        }

        private static string ExtractJsonBlock(string text, out string restAfterJson)
        {
            restAfterJson = string.Empty;
            var trimmed = text.Trim();

            var codeStart = trimmed.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (codeStart >= 0)
            {
                var start = trimmed.IndexOf('\n', codeStart) + 1;
                var searchFrom = start;
                var end = -1;
                while (searchFrom < trimmed.Length)
                {
                    var candidate = trimmed.IndexOf("```", searchFrom, StringComparison.Ordinal);
                    if (candidate < 0) break;
                    if (candidate > 0 && (trimmed[candidate - 1] == '\n' || trimmed[candidate - 1] == '\r'))
                    {
                        end = candidate;
                        break;
                    }
                    searchFrom = candidate + 3;
                }
                if (end > start)
                {
                    var jsonPart = trimmed.Substring(start, end - start).Trim();
                    if (end + 3 < trimmed.Length)
                        restAfterJson = trimmed.Substring(end + 3);
                    return jsonPart;
                }
            }

            if (trimmed.StartsWith("{"))
            {
                restAfterJson = string.Empty;
                return trimmed;
            }

            return null;
        }

        // Modelos débiles a veces alucinan sintaxis JS dentro del JSON: "a" + "b" + "c" en vez de
        // un solo string literal. Colapsa esas cadenas de concatenación uniendo el contenido y
        // descartando comillas/operador + intermedios, para que el JSON quede válido.
        private static string CollapseStringConcatenation(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length);
            int i = 0;
            while (i < json.Length)
            {
                if (json[i] != '"')
                {
                    sb.Append(json[i]);
                    i++;
                    continue;
                }

                int start = i;
                i = SkipStringLiteral(json, i);
                string content = json.Substring(start + 1, i - start - 2);
                var merged = new StringBuilder(content);

                int j = i;
                while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
                while (j < json.Length && json[j] == '+')
                {
                    int afterPlus = j + 1;
                    while (afterPlus < json.Length && char.IsWhiteSpace(json[afterPlus])) afterPlus++;
                    if (afterPlus >= json.Length || json[afterPlus] != '"') break;

                    int nextStart = afterPlus;
                    int nextEnd = SkipStringLiteral(json, nextStart);
                    merged.Append(json.Substring(nextStart + 1, nextEnd - nextStart - 2));

                    i = nextEnd;
                    j = i;
                    while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
                }

                sb.Append('"').Append(merged).Append('"');
            }
            return sb.ToString();
        }

        // Devuelve el índice justo después del string literal (incluye comillas), respetando \" internos.
        private static int SkipStringLiteral(string json, int startQuoteIndex)
        {
            int i = startQuoteIndex + 1;
            while (i < json.Length)
            {
                if (json[i] == '\\' && i + 1 < json.Length) { i += 2; continue; }
                if (json[i] == '"') { i++; break; }
                i++;
            }
            return i;
        }

        private static string SanitizeJsonStringValues(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length);
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];

                if (escaped)
                {
                    sb.Append(c);
                    escaped = false;
                    continue;
                }

                if (c == '\\' && inString)
                {
                    sb.Append(c);
                    escaped = true;
                    continue;
                }

                if (c == '"')
                {
                    inString = !inString;
                    sb.Append(c);
                    continue;
                }

                if (inString && (c == '\n' || c == '\r'))
                {
                    sb.Append(c == '\n' ? "\\n" : "\\r");
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static List<ToolCallEntry> ExtractXmlToolCalls(string text)
        {
            var result = new List<ToolCallEntry>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            var invokeRegex = new System.Text.RegularExpressions.Regex(@"<invoke\s+name=""([^""]+)"">(.*?)</invoke>",
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var paramRegex = new System.Text.RegularExpressions.Regex(@"<parameter\s+name=""([^""]+)"">([^<]*)</parameter>",
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            foreach (System.Text.RegularExpressions.Match invokeMatch in invokeRegex.Matches(text))
            {
                var toolName   = invokeMatch.Groups[1].Value.Trim();
                var paramsText = invokeMatch.Groups[2].Value;

                var entry = new ToolCallEntry { Tool = toolName, Parameters = new Dictionary<string, object>() };
                foreach (System.Text.RegularExpressions.Match paramMatch in paramRegex.Matches(paramsText))
                {
                    var key = paramMatch.Groups[1].Value.Trim();
                    var val = FilterSystemReminder(paramMatch.Groups[2].Value.Trim());
                    entry.Parameters[key] = val;
                }

                result.Add(entry);
            }
            return result;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static (string providerID, string modelID) SplitModel(string model)
        {
            if (string.IsNullOrWhiteSpace(model))
                return ("", "");

            var slash = model.IndexOf('/');
            if (slash > 0)
                return (model.Substring(0, slash), model.Substring(slash + 1));

            return ("anthropic", model);
        }

        private static string ReadContextFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                var content = File.ReadAllText(path, Encoding.UTF8);
                Log.Info($"[HttpClient] Contexto cargado: {content.Length} chars desde '{path}'.");
                return content;
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo leer contexto '{path}': {ex.Message}");
                return null;
            }
        }

        private static int ReadIntAny(JToken node, params string[] keys)
        {
            foreach (var key in keys)
            {
                var val = node[key];
                if (val != null)
                {
                    var i = val.Value<int?>() ?? 0;
                    if (i > 0) return i;
                }
            }
            return 0;
        }

        private static decimal ReadDecimalAny(JToken node, params string[] keys)
        {
            foreach (var key in keys)
            {
                var val = node[key];
                if (val != null)
                {
                    var d = val.Value<decimal?>() ?? 0m;
                    if (d > 0m) return d;
                }
            }
            return 0m;
        }

        private static string FilterSystemReminder(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return text.Replace("<system-reminder>", "").Replace("</system-reminder>", "");
        }

        private static LlmResponse Empty(string reason)
        {
            Log.Warn($"[HttpClient] {reason}");
            return new LlmResponse { Explanation = reason, Actions = new List<ToolCallEntry>() };
        }

        // Retorna límite de chars acumulados en noReply antes de resetear sesión: 3/4 de la
        // ventana de contexto real del modelo (deja lugar al resto de la conversación + salida).
        private long GetNoReplyLimit(string modelId)
        {
            var windowChars = GetModelContextTokens(modelId) * CharsPerToken;
            return windowChars * 3 / 4;
        }

        // Heurística ya usada en este archivo para estimar tokens desde chars (ver _noReplyStats).
        private const int CharsPerToken = 4;

        // Fallback SOLO si opencode serve no pudo responder qué ventana de contexto tiene el modelo
        // (endpoint caído, modelo no listado, etc.) — nunca es el valor "normal", es el piso de emergencia.
        private const long FallbackContextTokens = 8_000;

        // Presupuesto de chars para UNA inyección de contexto (static/dynamic/file) por noReply:
        // 1/4 de la ventana real del modelo, dejando lugar al resto de las inyecciones del mismo
        // turno, el historial de la sesión y la respuesta del modelo.
        private long GetContextInjectionCharBudget(string modelId)
        {
            var windowChars = GetModelContextTokens(modelId) * CharsPerToken;
            return windowChars / 4;
        }

        // Consulta la ventana de contexto REAL (en tokens) del modelo contra opencode serve
        // (GET config/providers, dato real del proveedor — ver docs.opencode.ai/docs/sdk, Model.limit.context).
        // Cacheada por modelo: un solo request HTTP por modelo por vida del proceso.
        private long GetModelContextTokens(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return FallbackContextTokens;

            lock (_sessionLock)
            {
                if (_contextLimitCache.TryGetValue(modelId, out var cached)) return cached;
            }

            long tokens;
            try
            {
                var (providerID, modelID) = SplitModel(modelId);
                var url  = $"{_serve.ServeUrl}config/providers";
                var json = GetJson(url);
                var obj  = JObject.Parse(json);

                var providers = obj["providers"] as JArray ?? new JArray();
                var provider = providers.FirstOrDefault(p =>
                    string.Equals((string)p["id"], providerID, StringComparison.OrdinalIgnoreCase));

                var contextToken = provider?["models"]?[modelID]?["limit"]?["context"];
                tokens = contextToken?.Value<long?>() ?? 0;

                if (tokens <= 0)
                {
                    Log.Warn($"[HttpClient] No encontré límite de contexto real para '{modelId}' en config/providers. Usando fallback de {FallbackContextTokens} tokens.");
                    tokens = FallbackContextTokens;
                }
                else
                {
                    Log.Info($"[HttpClient] Límite de contexto real para '{modelId}': {tokens} tokens (config/providers).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No pude consultar config/providers para '{modelId}': {ex.Message}. Usando fallback de {FallbackContextTokens} tokens.");
                tokens = FallbackContextTokens;
            }

            lock (_sessionLock) { _contextLimitCache[modelId] = tokens; }
            return tokens;
        }

        public void InvalidateSession(string gxSessionId)
        {
            var key = gxSessionId ?? "__default__";
            string oldSessionId = null;
            lock (_sessionLock)
            {
                _sessionMap.TryGetValue(key, out oldSessionId);
                _sessionMap.Remove(key);
                _staticInjectedSessions.RemoveWhere(k => k.StartsWith(key + "::", StringComparison.Ordinal));
                if (oldSessionId != null)
                {
                    _noReplyStats.Remove(oldSessionId);
                    _postMessageCount.Remove(oldSessionId);
                    _previousEmptyResponse.Remove(oldSessionId);
                }
            }
            SaveSessionMap();
        }

        public void Dispose()
        {
            try { _http?.Dispose(); } catch { /* best-effort */ }
        }

        // ── Persistencia del mapeo de sesiones (sobrevive a reinicios del coordinator) ─

        private void LoadSessionMap()
        {
            if (string.IsNullOrWhiteSpace(_sessionMapFile) || !File.Exists(_sessionMapFile))
                return;
            try
            {
                var json = File.ReadAllText(_sessionMapFile, Encoding.UTF8);
                var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    lock (_sessionLock)
                    {
                        foreach (var kv in dict)
                            if (!_sessionMap.ContainsKey(kv.Key))
                                _sessionMap[kv.Key] = kv.Value;
                    }
                    Log.Info($"[HttpClient] Mapa de sesiones cargado desde '{_sessionMapFile}': {dict.Count} entrada(s).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo cargar el mapa de sesiones: {ex.Message}");
            }
        }

        private void SaveSessionMap()
        {
            if (string.IsNullOrWhiteSpace(_sessionMapFile))
                return;
            try
            {
                Dictionary<string, string> copy;
                lock (_sessionLock) { copy = new Dictionary<string, string>(_sessionMap); }
                var dir = Path.GetDirectoryName(_sessionMapFile);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonConvert.SerializeObject(copy, Formatting.Indented);
                File.WriteAllText(_sessionMapFile, json, Encoding.UTF8);
                Log.Info($"[HttpClient] Mapa de sesiones guardado en '{_sessionMapFile}': {copy.Count} entrada(s).");
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo guardar el mapa de sesiones: {ex.Message}");
            }
        }
    }
}

