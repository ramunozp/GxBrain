using System;
using System.Collections.Generic;
using System.Threading;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Device flow de GitHub (OAuth App sin client secret): pide el código y hace polling hasta autorizar.</summary>
    public sealed class GitHubDeviceFlowClient
    {
        public const string DeviceCodeUrl = "https://github.com/login/device/code";
        public const string AccessTokenUrl = "https://github.com/login/oauth/access_token";
        public const string DeviceGrantType = "urn:ietf:params:oauth:grant-type:device_code";

        private static readonly GxLogger Log = GxLogger.For<GitHubDeviceFlowClient>();

        private readonly IGitHubTransport _http;
        private readonly string _clientId;
        private readonly Func<DateTime> _utcNow;
        private readonly Action<TimeSpan, CancellationToken> _sleep;

        public GitHubDeviceFlowClient(IGitHubTransport http, string clientId,
            Func<DateTime> utcNow = null, Action<TimeSpan, CancellationToken> sleep = null)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _clientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _sleep = sleep ?? ((span, ct) => ct.WaitHandle.WaitOne(span));
        }

        /// <summary>Pide el código de usuario. Null + motivo si falla (sin red incluido).</summary>
        public DeviceCodeInfo RequestCode(out string error)
        {
            try
            {
                // scope vacío: basta para leer el perfil público; GxBrain no pide acceso a repositorios.
                var resp = _http.PostForm(DeviceCodeUrl, new Dictionary<string, string>
                {
                    { "client_id", _clientId },
                    { "scope", "" }
                });
                if (resp.StatusCode < 200 || resp.StatusCode >= 300)
                    Log.Warn($"[Login] /login/device/code respondió HTTP {resp.StatusCode}.");
                return DeviceFlowParser.ParseDeviceCode(resp.Body, out error);
            }
            catch (GitHubNetworkException ex)
            {
                Log.Warn("[Login] " + ex.Message);
                error = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Hace polling respetando el intervalo (slow_down suma 5 s) hasta obtener token, error terminal,
        /// vencimiento del código o cancelación. Los cortes de red durante el polling no lo terminan.
        /// </summary>
        public DevicePollResult WaitForToken(DeviceCodeInfo info, CancellationToken ct)
        {
            int interval = Math.Max(1, info.IntervalSeconds);
            var deadline = _utcNow().AddSeconds(info.ExpiresInSeconds > 0 ? info.ExpiresInSeconds : 900);

            while (true)
            {
                _sleep(TimeSpan.FromSeconds(interval), ct);
                if (ct.IsCancellationRequested)
                    return new DevicePollResult { Kind = DevicePollKind.Cancelled };
                if (_utcNow() >= deadline)
                    return new DevicePollResult { Kind = DevicePollKind.Expired, ErrorCode = "expired_token" };

                DevicePollResult r;
                try
                {
                    var resp = _http.PostForm(AccessTokenUrl, new Dictionary<string, string>
                    {
                        { "client_id", _clientId },
                        { "device_code", info.DeviceCode },
                        { "grant_type", DeviceGrantType }
                    });
                    r = DeviceFlowParser.ParsePoll(resp.Body);
                }
                catch (GitHubNetworkException ex)
                {
                    Log.Warn("[Login] Polling sin conexión, se reintenta: " + ex.Message);
                    continue;
                }

                switch (r.Kind)
                {
                    case DevicePollKind.Pending:
                        continue;
                    case DevicePollKind.SlowDown:
                        interval = r.NewIntervalSeconds.HasValue && r.NewIntervalSeconds.Value > interval
                            ? r.NewIntervalSeconds.Value
                            : interval + DeviceFlowParser.SlowDownIncrementSeconds;
                        Log.Info($"[Login] GitHub pidió bajar el ritmo (slow_down); intervalo {interval}s.");
                        continue;
                    default:
                        return r;
                }
            }
        }
    }
}
