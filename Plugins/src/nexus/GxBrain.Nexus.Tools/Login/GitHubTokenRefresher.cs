using System;
using System.Collections.Generic;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Login
{
    public enum TokenRefreshStatus
    {
        /// <summary>GitHub entregó un token nuevo (y un refresh nuevo: el anterior deja de servir).</summary>
        Renewed,
        /// <summary>GitHub rechazó el refresh token (bad_refresh_token): hay que iniciar sesión de nuevo.</summary>
        Rejected,
        /// <summary>Sin conexión u otra respuesta: no se puede decidir; se conserva la sesión guardada.</summary>
        Unavailable
    }

    public sealed class TokenRefreshResult
    {
        public TokenRefreshStatus Status { get; set; }
        public DevicePollResult Token { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// Renueva el access token con el refresh token (POST /login/oauth/access_token, grant_type=refresh_token).
    /// Para tokens obtenidos con device flow GitHub no exige client_secret ("Required unless the token was
    /// generated using the device flow", docs de GitHub: Authorizing OAuth apps → Refreshing).
    /// </summary>
    public sealed class GitHubTokenRefresher
    {
        public const string RefreshGrantType = "refresh_token";
        private static readonly GxLogger Log = GxLogger.For<GitHubTokenRefresher>();

        private readonly IGitHubTransport _http;
        private readonly string _clientId;

        public GitHubTokenRefresher(IGitHubTransport http, string clientId)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _clientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
        }

        public TokenRefreshResult Refresh(string refreshToken)
        {
            if (string.IsNullOrEmpty(refreshToken))
                return new TokenRefreshResult { Status = TokenRefreshStatus.Rejected, Detail = "No hay refresh token guardado." };
            try
            {
                var resp = _http.PostForm(GitHubDeviceFlowClient.AccessTokenUrl, new Dictionary<string, string>
                {
                    { "client_id", _clientId },
                    { "grant_type", RefreshGrantType },
                    { "refresh_token", refreshToken }
                });
                var r = DeviceFlowParser.ParsePoll(resp.Body);
                if (r.Kind == DevicePollKind.Success)
                    return new TokenRefreshResult { Status = TokenRefreshStatus.Renewed, Token = r };

                var detail = $"HTTP {resp.StatusCode}, error='{r.ErrorCode}' {r.ErrorDescription}".Trim();
                if (r.ErrorCode == "bad_refresh_token")
                    return new TokenRefreshResult { Status = TokenRefreshStatus.Rejected, Detail = detail };
                Log.Warn("[Login] La renovación del token no se pudo completar: " + detail);
                return new TokenRefreshResult { Status = TokenRefreshStatus.Unavailable, Detail = detail };
            }
            catch (GitHubNetworkException ex)
            {
                Log.Warn("[Login] Renovación del token sin conexión: " + ex.Message);
                return new TokenRefreshResult { Status = TokenRefreshStatus.Unavailable, Detail = ex.Message };
            }
        }
    }
}
