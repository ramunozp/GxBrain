using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Operaciones mínimas que usa FreeModelHealthChecker: catálogo de modelos de la API 2.x y prueba
    // real (sesión temporal → modelo → prompt corto → borrar sesión). No toca el mapa de sesiones del chat.
    public sealed partial class OpenCodeHttpClient
    {
        /// <summary>Garantiza el serve y devuelve el JSON de GET /api/model. En el primer arranque
        /// opencode 2.x responde data:[] mientras carga: se reintenta hasta 5 veces.</summary>
        public string FetchModelCatalogJson(CancellationToken token)
        {
            _serve.EnsureRunningForModelHealthCheck(_workingDirectory); // libre del login
            string json = null;
            for (int i = 0; i < 5; i++)
            {
                token.ThrowIfCancellationRequested();
                json = GetJson(ApiUrl("model"));
                var data = JObject.Parse(json)["data"] as JArray;
                if (data != null && data.Count > 0) return json;
                if (token.WaitHandle.WaitOne(1500)) token.ThrowIfCancellationRequested();
            }
            return json;
        }

        /// <summary>Prueba un modelo con una sesión temporal. Devuelve null si respondió con texto;
        /// si no, el motivo del fallo. La sesión se elimina siempre (DELETE /api/session/{id}).</summary>
        public string ProbeModel(string model, string prompt, int timeoutSec, CancellationToken token)
        {
            string sessionId = null;
            try
            {
                var created = PostJson(ApiUrl("session"), "{}", token, "model-probe", 15);
                sessionId = JObject.Parse(created)["data"]?["id"]?.ToString();
                if (string.IsNullOrWhiteSpace(sessionId)) return "sin id de sesión";
                SetSessionModel(sessionId, model, token, 15);
                var resp = PromptAndWait(sessionId, prompt, token, timeoutSec, "model-probe");
                var parts = JObject.Parse(resp)["parts"] as JArray;
                var text = parts != null && parts.Count > 0 ? parts[0]["text"]?.ToString() : null;
                return string.IsNullOrWhiteSpace(text) ? "respuesta vacía" : null;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                var m = ex.Message ?? "error";
                return m.Length > 300 ? m.Substring(0, 300) : m;
            }
            finally
            {
                if (sessionId != null) DeleteOpenCodeSession(sessionId);
            }
        }

        private void DeleteOpenCodeSession(string opencodeSessionId)
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                {
                    var request = new HttpRequestMessage(HttpMethod.Delete, ApiUrl("session/" + opencodeSessionId));
                    if (!string.IsNullOrEmpty(_serveAuthHeader))
                        request.Headers.Authorization = System.Net.Http.Headers.AuthenticationHeaderValue.Parse(_serveAuthHeader);
                    _http.SendAsync(request, cts.Token).GetAwaiter().GetResult().Dispose();
                }
            }
            catch (Exception ex) { Log.Warn($"[HttpClient] No se pudo borrar la sesión de prueba '{opencodeSessionId}': {ex.Message}"); }
        }
    }
}
