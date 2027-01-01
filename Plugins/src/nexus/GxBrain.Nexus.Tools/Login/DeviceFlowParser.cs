using System;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Interpreta las respuestas JSON del device flow de GitHub (sin red, sin estado).</summary>
    public static class DeviceFlowParser
    {
        public const int DefaultIntervalSeconds = 5;
        public const int SlowDownIncrementSeconds = 5;

        /// <summary>Respuesta de /login/device/code. Devuelve null y un motivo si no es válida.</summary>
        public static DeviceCodeInfo ParseDeviceCode(string body, out string error)
        {
            error = null;
            JObject j;
            if (!TryParse(body, out j)) { error = "Respuesta ilegible de GitHub."; return null; }

            var err = (string)j["error"];
            if (!string.IsNullOrEmpty(err))
            {
                error = Describe(err, (string)j["error_description"]);
                return null;
            }

            var info = new DeviceCodeInfo
            {
                DeviceCode = (string)j["device_code"],
                UserCode = (string)j["user_code"],
                VerificationUri = (string)j["verification_uri"],
                ExpiresInSeconds = ToInt(j["expires_in"], 900),
                IntervalSeconds = ToInt(j["interval"], DefaultIntervalSeconds)
            };
            if (info.IntervalSeconds < 1) info.IntervalSeconds = DefaultIntervalSeconds;
            if (string.IsNullOrEmpty(info.DeviceCode) || string.IsNullOrEmpty(info.UserCode) || string.IsNullOrEmpty(info.VerificationUri))
            {
                error = "GitHub no devolvió un código de dispositivo completo.";
                return null;
            }
            return info;
        }

        /// <summary>
        /// Respuesta de /login/oauth/access_token: sirve para el polling del device flow y para la renovación
        /// con refresh_token (mismo formato; error 'bad_refresh_token' si el refresh ya no sirve).
        /// </summary>
        public static DevicePollResult ParsePoll(string body)
        {
            JObject j;
            if (!TryParse(body, out j))
                return new DevicePollResult { Kind = DevicePollKind.Error, ErrorCode = "invalid_response", ErrorDescription = "Respuesta ilegible de GitHub." };

            var token = (string)j["access_token"];
            if (!string.IsNullOrEmpty(token))
                return new DevicePollResult
                {
                    Kind = DevicePollKind.Success,
                    AccessToken = token,
                    RefreshToken = (string)j["refresh_token"],
                    AccessExpiresInSeconds = ToInt(j["expires_in"], 0)
                };

            var code = (string)j["error"] ?? "unknown";
            var desc = (string)j["error_description"];
            var r = new DevicePollResult { ErrorCode = code, ErrorDescription = desc };
            switch (code)
            {
                case "authorization_pending": r.Kind = DevicePollKind.Pending; break;
                case "slow_down":
                    r.Kind = DevicePollKind.SlowDown;
                    if (j["interval"] != null) r.NewIntervalSeconds = ToInt(j["interval"], 0);
                    break;
                case "expired_token": r.Kind = DevicePollKind.Expired; break;
                case "access_denied": r.Kind = DevicePollKind.Denied; break;
                default: r.Kind = DevicePollKind.Error; break;
            }
            return r;
        }

        private static string Describe(string code, string description) =>
            string.IsNullOrEmpty(description) ? code : code + ": " + description;

        private static bool TryParse(string body, out JObject j)
        {
            j = null;
            if (string.IsNullOrWhiteSpace(body)) return false;
            try { j = JObject.Parse(body); return true; }
            catch (Exception) { return false; }
        }

        private static int ToInt(JToken t, int fallback)
        {
            if (t == null) return fallback;
            int v;
            return int.TryParse(t.ToString(), out v) ? v : fallback;
        }
    }
}
