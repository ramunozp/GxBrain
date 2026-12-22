using System;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Nombres de las tools de login: las únicas que se publican y se pueden llamar sin sesión de GitHub.</summary>
    public static class LoginToolNames
    {
        public const string Login = "gxbrain_login";
        public const string LoginStatus = "gxbrain_login_status";
        public const string WhoAmI = "gxbrain_whoami";
        public const string Logout = "gxbrain_logout";

        public const string RequiredMessage = "GxBrain requiere iniciar sesión con GitHub. Llama a gxbrain_login.";

        public static bool IsLoginTool(string name)
        {
            return string.Equals(name, Login, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, LoginStatus, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, WhoAmI, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, Logout, StringComparison.OrdinalIgnoreCase);
        }
    }
}
