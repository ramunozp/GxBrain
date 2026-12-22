using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>Mensajes del panel que se atienden sin sesión de GitHub: solo los que permiten iniciar sesión.</summary>
    public static class PanelLoginPolicy
    {
        // init pinta la tarjeta de login; log y htmlReady son diagnóstico/arranque del WebBrowser.
        private static readonly HashSet<string> AllowedWithoutLogin = new HashSet<string>(StringComparer.Ordinal)
        {
            "loginStart", "loginLogout", "loginRefresh", "loginCopyCode", "init", "openExternalUrl", "log", "htmlReady"
        };

        public static bool IsAllowedWithoutLogin(string type) => type != null && AllowedWithoutLogin.Contains(type);
    }
}
