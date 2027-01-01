using System;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Login
{
    public sealed class GitHubUser
    {
        public string Login { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }
        public long Id { get; set; }
    }

    public enum IdentityStatus
    {
        Ok,
        /// <summary>HTTP 401: el token ya no es válido.</summary>
        Unauthorized,
        /// <summary>Sin conectividad: no se pudo decidir.</summary>
        Offline,
        /// <summary>Otra respuesta (rate limit, 5xx, cuerpo inválido): no se puede decidir sobre el token.</summary>
        Error
    }

    public sealed class IdentityResult
    {
        public IdentityStatus Status { get; set; }
        public GitHubUser User { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>GET https://api.github.com/user con el token: identidad de la cuenta.</summary>
    public sealed class GitHubIdentityClient
    {
        public const string UserUrl = "https://api.github.com/user";
        private static readonly GxLogger Log = GxLogger.For<GitHubIdentityClient>();
        private readonly IGitHubTransport _http;

        public GitHubIdentityClient(IGitHubTransport http)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
        }

        public IdentityResult GetUser(string token)
        {
            try
            {
                var resp = _http.GetWithBearer(UserUrl, token);
                if (resp.StatusCode == 401)
                {
                    string msg = null;
                    try { msg = (string)JObject.Parse(resp.Body ?? "{}")["message"]; }
                    catch (Newtonsoft.Json.JsonException ex) { Log.Warn("[Login] Cuerpo del 401 ilegible: " + ex.Message); }
                    return new IdentityResult
                    {
                        Status = IdentityStatus.Unauthorized,
                        Detail = $"GitHub respondió 401 (mensaje='{msg ?? "(sin mensaje)"}', request-id={resp.RequestId ?? "(sin id)"})."
                    };
                }
                if (resp.StatusCode != 200)
                {
                    Log.Warn($"[Login] GET /user respondió HTTP {resp.StatusCode}.");
                    return new IdentityResult { Status = IdentityStatus.Error, Detail = $"GitHub respondió HTTP {resp.StatusCode}." };
                }
                var j = JObject.Parse(resp.Body);
                var login = (string)j["login"];
                if (string.IsNullOrEmpty(login))
                    return new IdentityResult { Status = IdentityStatus.Error, Detail = "La respuesta de GitHub no trae 'login'." };
                long id; long.TryParse((string)j["id"], out id);
                return new IdentityResult
                {
                    Status = IdentityStatus.Ok,
                    User = new GitHubUser { Login = login, Name = (string)j["name"], AvatarUrl = (string)j["avatar_url"], Id = id }
                };
            }
            catch (GitHubNetworkException ex)
            {
                Log.Warn("[Login] " + ex.Message);
                return new IdentityResult { Status = IdentityStatus.Offline, Detail = ex.Message };
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException)
            {
                Log.Warn("[Login] Respuesta ilegible de GET /user: " + ex.Message);
                return new IdentityResult { Status = IdentityStatus.Error, Detail = "Respuesta ilegible de GitHub." };
            }
        }
    }
}
