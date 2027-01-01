using System;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Sesión de GitHub tal como se guarda: token + datos para renovarlo + datos de perfil para mostrar sin conexión.
    /// </summary>
    public sealed class StoredLogin
    {
        public string Token { get; set; }
        public string Login { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }
        public long UserId { get; set; }

        /// <summary>Refresh token de GitHub (si la OAuth App usa tokens que vencen). Null en sesiones antiguas.</summary>
        public string RefreshToken { get; set; }

        /// <summary>Cuándo vence el access token (UTC). Null = GitHub no informó vencimiento.</summary>
        public DateTime? AccessExpiresAtUtc { get; set; }

        /// <summary>
        /// Cuándo inició sesión el usuario con el device flow (UTC). Las renovaciones NO lo cambian:
        /// a los 30 días desde aquí se pide login de nuevo, se use o no GxBrain.
        /// </summary>
        public DateTime? LoggedInAtUtc { get; set; }

        public StoredLogin Copy() => new StoredLogin
        {
            Token = Token, Login = Login, Name = Name, AvatarUrl = AvatarUrl, UserId = UserId,
            RefreshToken = RefreshToken, AccessExpiresAtUtc = AccessExpiresAtUtc, LoggedInAtUtc = LoggedInAtUtc
        };
    }
}
