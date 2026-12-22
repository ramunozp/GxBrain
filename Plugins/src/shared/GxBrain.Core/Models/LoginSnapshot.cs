using System;

namespace GxBrain.Core.Models
{
    /// <summary>Estados del login con GitHub.</summary>
    public enum LoginState
    {
        /// <summary>Sin sesión de GitHub.</summary>
        NotLoggedIn = 0,
        /// <summary>Device flow en curso: se mostró un código y se espera que el usuario lo autorice.</summary>
        WaitingForCode = 1,
        /// <summary>Hay sesión de GitHub (guardada y/o validada).</summary>
        LoggedIn = 2
    }

    /// <summary>
    /// Foto inmutable del estado del login. Nunca contiene el token de acceso.
    /// </summary>
    public sealed class LoginSnapshot
    {
        public LoginState State { get; set; }
        public string Login { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }
        public long UserId { get; set; }

        /// <summary>Código que el usuario escribe en GitHub (solo en <see cref="LoginState.WaitingForCode"/>).</summary>
        public string UserCode { get; set; }
        /// <summary>URL donde se escribe el código (solo en <see cref="LoginState.WaitingForCode"/>).</summary>
        public string VerificationUri { get; set; }
        public DateTime? CodeExpiresAtUtc { get; set; }

        /// <summary>true = la sesión se confirmó contra GitHub en esta ejecución; false = es la guardada (p. ej. sin internet).</summary>
        public bool ValidatedOnline { get; set; }

        /// <summary>
        /// Último motivo por el que no hay sesión (código vencido, acceso denegado, token revocado, sin red).
        /// Null si no hubo falla. Texto legible, sin datos sensibles.
        /// </summary>
        public string LastFailure { get; set; }

        public bool IsLoggedIn => State == LoginState.LoggedIn;
    }
}
