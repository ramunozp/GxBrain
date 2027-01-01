namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Respuesta de POST /login/device/code.</summary>
    public sealed class DeviceCodeInfo
    {
        public string DeviceCode { get; set; }
        public string UserCode { get; set; }
        public string VerificationUri { get; set; }
        public int ExpiresInSeconds { get; set; }
        public int IntervalSeconds { get; set; }
    }

    public enum DevicePollKind
    {
        /// <summary>authorization_pending: el usuario aún no autoriza.</summary>
        Pending,
        /// <summary>slow_down: hay que aumentar el intervalo.</summary>
        SlowDown,
        /// <summary>expired_token: el código venció.</summary>
        Expired,
        /// <summary>access_denied: el usuario canceló en GitHub.</summary>
        Denied,
        /// <summary>Hay access_token.</summary>
        Success,
        /// <summary>Cualquier otro error (cliente mal configurado, device flow deshabilitado, respuesta ilegible).</summary>
        Error,
        /// <summary>El polling se canceló localmente (cierre de sesión).</summary>
        Cancelled
    }

    /// <summary>Resultado de un intento de polling a /login/oauth/access_token.</summary>
    public sealed class DevicePollResult
    {
        public DevicePollKind Kind { get; set; }
        public string AccessToken { get; set; }
        /// <summary>refresh_token: solo si la OAuth App usa tokens que vencen.</summary>
        public string RefreshToken { get; set; }
        /// <summary>expires_in del access token en segundos (0 = no informado: el token no vence).</summary>
        public int AccessExpiresInSeconds { get; set; }
        public int? NewIntervalSeconds { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorDescription { get; set; }
    }
}
