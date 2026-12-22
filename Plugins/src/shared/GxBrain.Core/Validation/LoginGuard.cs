using GxBrain.Core.Interfaces;

namespace GxBrain.Core.Validation
{
    /// <summary>
    /// Único punto de verdad del login obligatorio. Falla CERRADO: sin servicio de login o sin sesión
    /// de GitHub, GxBrain no hace nada.
    /// </summary>
    public static class LoginGuard
    {
        public static bool IsAllowed(ILoginService login) => login != null && login.IsLoggedIn;
    }
}
