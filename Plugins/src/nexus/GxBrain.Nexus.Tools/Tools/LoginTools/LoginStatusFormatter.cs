using GxBrain.Core.Models;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Convierte un <see cref="LoginSnapshot"/> en el objeto que devuelven las tools de login (sin token).</summary>
    internal static class LoginStatusFormatter
    {
        public static object ToResult(LoginSnapshot s)
        {
            switch (s.State)
            {
                case LoginState.LoggedIn:
                    return new
                    {
                        status = "logged_in",
                        login = s.Login,
                        name = s.Name,
                        avatarUrl = s.AvatarUrl,
                        validatedOnline = s.ValidatedOnline,
                        message = $"Sesión iniciada como {s.Login}. Si solo ves las tools de login, reconecta el servidor MCP gxbrain."
                    };
                case LoginState.WaitingForCode:
                    return new
                    {
                        status = "waiting_for_code",
                        userCode = s.UserCode,
                        verificationUri = s.VerificationUri,
                        expiresAtUtc = s.CodeExpiresAtUtc,
                        instruction = "Abre la URL e ingresa el código; luego llama gxbrain_login_status.",
                        notice = GxBrain.Nexus.Tools.Login.UsadoPorConfig.Aviso
                    };
                default:
                    return new
                    {
                        status = string.IsNullOrEmpty(s.LastFailure) ? "not_logged_in" : "failed",
                        message = string.IsNullOrEmpty(s.LastFailure)
                            ? "No hay sesión. Llama a gxbrain_login."
                            : s.LastFailure
                    };
            }
        }
    }
}
