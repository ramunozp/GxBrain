using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Envía prompts al opencode serve vía HTTP POST.
    // Una instancia por GxBrainCoordinator; reutiliza HttpClient y sesión opencode.
    public sealed partial class OpenCodeHttpClient : ILlmRunner, IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<OpenCodeHttpClient>();

        private readonly OpenCodeServeRunner _serve;
        private string                       _workingDirectory;
        private readonly HttpClient          _http;
        private readonly object              _sessionLock = new object();
        private readonly string             _serveAuthHeader;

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

            // cts.Cancel() SOLO corta nuestra espera local (el POST /session/.../message que
            // hicimos nosotros) — opencode serve, del otro lado, sigue generando y llamando a sus
            // tools (lectura Y escritura vía MCP) hasta terminar solo, ajeno por completo a que ya
            // dejamos de esperar la respuesta. Bug real, reproducido: "Detener" liberaba el panel
            // de inmediato pero el turno seguía trabajando "por detrás" (creando/limpiando
            // GxBTmp_*, llamando tools) porque nada le avisaba al PROCESO de opencode que pare.
            // opencode expone POST /session/{id}/abort para esto — se dispara best-effort en
            // background, sin bloquear al llamador (corre en el hilo de UI del panel).
            string opencodeSessionId;
            lock (_sessionLock) { _sessionMap.TryGetValue(key, out opencodeSessionId); }
            if (!string.IsNullOrEmpty(opencodeSessionId))
                Task.Run(() => AbortOpenCodeSession(opencodeSessionId));

            return true;
        }

        // Mismo efecto que cerrar y volver a abrir GeneXus, pero solo sobre el proceso opencode serve
        // de ESTA KB: lo mata (taskkill /T, ver OpenCodeServeRunner.Stop) y lo levanta de cero. A
        // diferencia de CancelRun (best-effort, cts.Cancel() + abort HTTP que opencode puede ignorar
        // o perder por carrera si la respuesta ya venía en camino), matar el proceso es determinístico:
        // no puede terminar de responder ni seguir llamando tools "por detrás" si ya no existe.
        // Pedido explícito del usuario (2026-07-19): el botón "Detener" debe producir el mismo efecto
        // en los procesos de GxBrain que cerrar/reabrir GeneXus, no solo pedir cortésmente que pare.
        public void KillAndRestartServe()
        {
            Log.Info("[HttpClient] KillAndRestartServe: matando el proceso opencode serve (efecto = cerrar/reabrir GeneXus).");
            try { _serve.Stop(); }
            catch (Exception ex) { Log.Warn("[HttpClient] KillAndRestartServe: Stop falló: " + ex.Message); }
            try { _serve.EnsureRunning(_workingDirectory); }
            catch (Exception ex) { Log.Warn("[HttpClient] KillAndRestartServe: EnsureRunning falló: " + ex.Message); }
        }

        private void AbortOpenCodeSession(string opencodeSessionId)
        {
            try
            {
                var url = $"{_serve.ServeUrl}session/{opencodeSessionId}/abort";
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, url)
                    { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
                    if (!string.IsNullOrEmpty(_serveAuthHeader))
                        request.Headers.Authorization = System.Net.Http.Headers.AuthenticationHeaderValue.Parse(_serveAuthHeader);
                    var response = _http.SendAsync(request, cts.Token).GetAwaiter().GetResult();
                    Log.Info($"[HttpClient] Abort opencode session '{opencodeSessionId}': {(int)response.StatusCode}.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo abortar la sesión opencode '{opencodeSessionId}': {ex.Message}");
            }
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
            var purposeTag = string.IsNullOrWhiteSpace(options.Purpose) ? "(sin-purpose)" : options.Purpose;
            Log.Info($"[HttpClient] Run. Propósito={purposeTag} Sesión={options.SessionId} Agente={options.AgentType} Modelo={options.Model}. PromptLen={promptText.Length}.");

            // CancelGroupId permite que Run() con un SessionId único (ej. la sesión descartable de
            // TryRecordLearnedRule) siga siendo cancelable por stopPrompt bajo la sesión GxBrain real.
            var runCtsKey = options.CancelGroupId ?? options.SessionId ?? "__default__";
            CancellationTokenSource runCts;
            bool ownsRunCts;
            lock (_sessionLock)
            {
                // Si ya hay un CTS vivo para esta clave, viene de BeginTurn() (el turno completo: este
                // Run() + el DryRun/Sentinel que corre entre llamadas al LLM) o de un Run() anterior del
                // MISMO turno — reusarlo es lo que hace que "Detener" corte de una sin importar en qué
                // paso caiga el clic. Antes ACÁ se creaba siempre un CTS nuevo (reemplazando y disponiendo
                // el anterior), así que un Cancel() pedido mientras el turno estaba en DryRun (sin ningún
                // Run() en vuelo) se perdía: el próximo Run() de ese mismo turno arrancaba con un token
                // limpio, sin rastro de que se había pedido parar. Si el existente ya está cancelado, se
                // reusa igual — el Token cancelado se propaga de inmediato a esta llamada también.
                if (_activeRunCts.TryGetValue(runCtsKey, out var existing))
                {
                    runCts = existing;
                    ownsRunCts = false;
                }
                else
                {
                    runCts = new CancellationTokenSource();
                    _activeRunCts[runCtsKey] = runCts;
                    ownsRunCts = true;
                }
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
                bool didReset = false;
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
                        didReset = true;
                        Log.Warn($"[HttpClient] Nueva sesión opencode creada tras reset: {opencodeSessionId}.");
                    }
                }

                // 2c. Tras un reset, inyectar el resumen acumulado de la sesión (si hay) en vez de
                // arrancar en blanco — preserva continuidad de la conversación sin arrastrar el
                // historial completo que fue lo que disparó el reset. Best-effort: si falla, la sesión
                // sigue funcionando igual, solo sin ese resumen.
                if (didReset)
                {
                    string summary;
                    lock (_sessionLock) { _sessionSummaries.TryGetValue(gxSessionKey, out summary); }
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        try
                        {
                            SendNoReply(opencodeSessionId,
                                "Resumen de la conversación previa a este punto (el historial completo se " +
                                "reinició por tamaño, esto es lo relevante que ya se hizo/habló):\n" + summary,
                                options.Model, runCts.Token);
                            Log.Info($"[HttpClient] Resumen de sesión previa inyectado tras reset ({summary.Length} chars).");
                        }
                        catch (Exception ex) { Log.Warn("[HttpClient] No se pudo inyectar resumen tras reset: " + ex.Message); }
                    }
                }

// 3. Inyectar contexto estático (una sola vez por sesión+agentType+CONTENIDO via noReply)
                // La key incluye un hash del contenido (no solo sesión+agentType) — a propósito, pedido
                // explícito del usuario (2026-07-19): el bloque "estable" (system prompt + RAG/skill del
                // tipo detectado + límites de KB) sí puede legítimamente cambiar dentro de la MISMA
                // sesión (el usuario pasa a editar un objeto de otro tipo, cambia el recordatorio
                // periódico cada 10 mensajes, cambian los límites de la KB) — un key fijo por
                // sesión+agente lo mandaría UNA sola vez para siempre y nunca lo actualizaría. Con el
                // hash: contenido repetido → mismo key → se salta (evita apilar copias casi idénticas
                // turno a turno, que era el bug real: la sesión de opencode nunca olvida sus mensajes
                // anteriores, así que sin este dedup el modelo recibía N copias del mismo bloque hacia
                // el turno N). Contenido distinto → key nueva → se inyecta, y queda cacheada por si ese
                // mismo contenido vuelve a repetirse más adelante (ej. el usuario vuelve al mismo tipo).
                if (!string.IsNullOrWhiteSpace(options.StaticContext))
                {
                    var staticBaseKey = (options.SessionId ?? "__default__") + "::" + (options.AgentType ?? "build");
                    var staticKey = staticBaseKey + "::" + ComputeContentHash(options.StaticContext);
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
                // Solo se limpia acá si este Run() fue quien lo creó (llamada huérfana, fuera de un
                // BeginTurn()/EndTurn() — ej. el resumen de turno en segundo plano). El CTS de un turno
                // registrado por BeginTurn() debe seguir vivo después de que ESTE Run() termine: todavía
                // falta DryRun/Sentinel (y, si corrige, otro Run() más) antes de que el turno realmente
                // termine — EndTurn() es quien lo remueve y dispone.
                if (ownsRunCts)
                {
                    lock (_sessionLock)
                    {
                        if (_activeRunCts.TryGetValue(runCtsKey, out var cur) && ReferenceEquals(cur, runCts))
                            _activeRunCts.Remove(runCtsKey);
                    }
                    runCts.Dispose();
                }
            }
        }

        // Marca el inicio de un turno cancelable de punta a punta (LLM + DryRun + ciclos de Sentinel),
        // no solo la llamada HTTP al LLM que esté en vuelo en ese instante. El Token devuelto se pasa
        // explícitamente a DryRunEngine.ValidateStrong y a IGxRefinerService.Refine, así "Detener" corta
        // también el trabajo síncrono contra el SDK de GeneXus entre llamadas al LLM (antes se perdía
        // ahí: ver comentario en Run()). Debe ir siempre emparejado con EndTurn() (try/finally) para no
        // dejar el CTS del turno anterior colgado y confundido con el siguiente prompt del usuario.
        public CancellationToken BeginTurn(string sessionId)
        {
            var key = sessionId ?? "__default__";
            var cts = new CancellationTokenSource();
            lock (_sessionLock)
            {
                if (_activeRunCts.TryGetValue(key, out var stale))
                    try { stale.Dispose(); } catch { /* best-effort */ }
                _activeRunCts[key] = cts;
            }
            return cts.Token;
        }

        // Cierra el turno abierto por BeginTurn(): sin esto, un turno que YA terminó (con éxito, error o
        // cancelación) dejaría su CTS registrado — un CancelRun() tardío de un clic duplicado, o el
        // próximo BeginTurn() del siguiente prompt, se confundiría con el estado del turno anterior.
        public void EndTurn(string sessionId)
        {
            var key = sessionId ?? "__default__";
            CancellationTokenSource cts;
            lock (_sessionLock)
            {
                if (!_activeRunCts.TryGetValue(key, out cts)) return;
                _activeRunCts.Remove(key);
            }
            try { cts.Dispose(); } catch { /* best-effort */ }
        }

        public void Dispose()
        {
            try { _http?.Dispose(); } catch { /* best-effort */ }
        }
    }
}

