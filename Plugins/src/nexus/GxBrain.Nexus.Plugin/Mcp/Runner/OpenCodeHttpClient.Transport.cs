using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Transporte HTTP crudo contra opencode serve: POST con retry/timeout progresivo, GET simple,
    // y la lectura de stream con heartbeat. Sin conocimiento de sesión ni de formato de mensaje —
    // eso vive en OpenCodeHttpClient.cs / OpenCodeHttpClient.Session.cs.
    public sealed partial class OpenCodeHttpClient
    {
        private async Task<string> PostJsonAsync(string url, string jsonBody, CancellationToken externalToken, string tag = null,
            int? timeoutSecondsOverride = null)
        {
            var tagLabel = string.IsNullOrWhiteSpace(tag) ? "(sin-purpose)" : tag;
            const int maxRetries = 3;
            var delay = TimeSpan.FromSeconds(1);
            // timeoutSecondsOverride viene de LlmRunOptions.TimeoutSeconds (por-llamada) — nunca leer
            // el campo TimeoutSeconds compartido del cliente si el llamador especificó uno propio. Ver
            // comentario en LlmRunOptions.TimeoutSeconds: el campo compartido, mutado con try/finally
            // por varios llamadores, se corrompía entre hilos cuando un agente de fondo (Task.Run)
            // corría en paralelo con una clasificación rápida del chat.
            int effectiveTimeout = timeoutSecondsOverride ?? TimeoutSeconds;
            int firstAttemptTimeoutSec = effectiveTimeout > 0 ? effectiveTimeout : 120;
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
                        Log.Info($"[HttpClient:PostJson] Propósito={tagLabel} intento={attempt}/{maxRetries} url={url} bodyLen={jsonBody.Length} timeout={timeoutSec}s");
                        var sendSw = System.Diagnostics.Stopwatch.StartNew();

                        // Timeout DURO, independiente del CancellationToken: en .NET Framework 4.8,
                        // SendAsync a veces no respeta el token de un request ya en camino (misma
                        // limitación conocida que la lectura del stream, ver comentario más abajo) — sin
                        // este backstop, la corrida quedaba colgada para siempre (bug real, reproducido
                        // en vivo repetidas veces 2026-07-22/23: el log nunca mostraba ni "Timeout en
                        // intento" pese a superar largamente el timeout configurado, y el semáforo de
                        // agentes quedaba tomado con todo lo demás en cola detrás). El Task.Delay de aquí
                        // NO depende de cts.Token a propósito — tiene que dispararse SIEMPRE a los
                        // timeoutSec, incluso si SendAsync ignora la cancelación por completo.
                        var sendTask = _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        var hardTimeoutTask = Task.Delay(TimeSpan.FromSeconds(timeoutSec));
                        var winner = await Task.WhenAny(sendTask, hardTimeoutTask);
                        if (winner == hardTimeoutTask)
                        {
                            timeoutCts.Cancel(); // best-effort: si SendAsync sí llega a mirar el token más tarde, corta
                            throw new OperationCanceledException($"Timeout duro tras {timeoutSec}s — SendAsync no respondió ni se canceló.");
                        }
                        response = await sendTask;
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
                            throw new InvalidOperationException($"opencode serve respondió {(int)response.StatusCode} a POST {url}: {(string.IsNullOrWhiteSpace(errorBody) ? "(cuerpo vacío)" : errorBody)}");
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
                        catch (Exception exInfo) { Log.Warn("[OpenCodeHttp] No se pudo leer el detalle de la respuesta: " + exInfo.Message); }
                        if (attempt < maxRetries)
                        {
                            Log.Warn($"[HttpClient] Timeout en intento={attempt}/{maxRetries}. Propósito={tagLabel}. " +
                                     $"Elapsed={elapsedMs}ms timeout={timeoutSec}s. " +
                                     $"BodyLen={jsonBody.Length}. " +
                                     $"RespInfo={respInfo}. " +
                                     $"Reintentando en {delay.TotalSeconds}s con timeout={retryTimeoutSec}s...");
                            await Task.Delay(delay);
                            delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
                        }
                        else
                        {
                            Log.Warn($"[HttpClient] Timeout en intento={attempt}/{maxRetries} (final). Propósito={tagLabel}. " +
                                     $"Elapsed={elapsedMs}ms timeout={timeoutSec}s. " +
                                     $"BodyLen={jsonBody.Length}. " +
                                     $"RespInfo={respInfo}. " +
                                     $"Se agotaron los reintentos.");
                            var tex2 = new TimeoutException($"El modelo no respondió tras {maxRetries} intentos ({firstAttemptTimeoutSec}s + {maxRetries - 1}x{retryTimeoutSec}s). Propósito={tagLabel}.");
                            tex2.Data["TimeoutSeconds"] = timeoutSec;
                            tex2.Data["Purpose"] = tagLabel;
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

        private string PostJson(string url, string jsonBody, CancellationToken externalToken, string tag = null,
            int? timeoutSecondsOverride = null)
        {
            return PostJsonAsync(url, jsonBody, externalToken, tag, timeoutSecondsOverride).GetAwaiter().GetResult();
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
                    throw new InvalidOperationException($"opencode serve respondió {(int)response.StatusCode} a GET {url}: {(string.IsNullOrWhiteSpace(body) ? "(cuerpo vacío)" : body)}");
                return body;
            }
        }

        private string GetJson(string url)
        {
            return GetJsonAsync(url).GetAwaiter().GetResult();
        }
    }
}
