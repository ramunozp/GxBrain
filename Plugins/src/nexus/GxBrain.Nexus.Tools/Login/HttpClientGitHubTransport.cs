using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Transporte real sobre HttpClient (TLS 1.2 forzado: .NET 4.8 puede arrancar con protocolos viejos).</summary>
    public sealed class HttpClientGitHubTransport : IGitHubTransport, IDisposable
    {
        private static readonly GxBrain.Logging.GxLogger Log = GxBrain.Logging.GxLogger.For<HttpClientGitHubTransport>();
        private readonly HttpClient _http;

        public HttpClientGitHubTransport()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch (Exception ex) { Log.Warn("[Login] No se pudo forzar TLS 1.2: " + ex.Message); }
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("GxBrain");
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        public GitHubHttpResult PostForm(string url, IDictionary<string, string> form)
        {
            try
            {
                using (var content = new FormUrlEncodedContent(form))
                using (var resp = _http.PostAsync(url, content).GetAwaiter().GetResult())
                    return Read(resp);
            }
            catch (Exception ex) when (IsNetwork(ex))
            {
                throw new GitHubNetworkException("No se pudo contactar a GitHub: " + Root(ex).Message, ex);
            }
        }

        public GitHubHttpResult GetWithBearer(string url, string bearerToken)
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
                    using (var resp = _http.SendAsync(req).GetAwaiter().GetResult())
                        return Read(resp);
                }
            }
            catch (Exception ex) when (IsNetwork(ex))
            {
                throw new GitHubNetworkException("No se pudo contactar a GitHub: " + Root(ex).Message, ex);
            }
        }

        private static GitHubHttpResult Read(HttpResponseMessage resp)
        {
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            string requestId = null;
            IEnumerable<string> ids;
            if (resp.Headers.TryGetValues("X-GitHub-Request-Id", out ids))
                foreach (var id in ids) { requestId = id; break; }
            return new GitHubHttpResult { StatusCode = (int)resp.StatusCode, Body = body, RequestId = requestId };
        }

        private static bool IsNetwork(Exception ex) =>
            ex is HttpRequestException || ex is WebException || ex is System.Threading.Tasks.TaskCanceledException || ex is System.IO.IOException;

        private static Exception Root(Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        public void Dispose() => _http.Dispose();
    }
}
