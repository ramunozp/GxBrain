using System;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Login;
using GxBrain.Nexus.Tools.Tools.LoginTools;

namespace GxBrain.Nexus.Plugin
{
    // Login con GitHub: conecta el LoginService (compartido con las tools MCP) con el panel del chat.
    public partial class GxBrainCoordinator
    {
        // Misma instancia que reciben ToolRegistry y McpHttpServer: chat y consola ven la misma sesión.
        private ILoginService _login;

        private void EnsureLoginService()
        {
            if (_login != null) return;
            try
            {
                var svc = LoginServiceFactory.CreateDefault();
                svc.StateChanged += _ => PushLoginState();
                _login = svc;
            }
            catch (Exception ex)
            {
                Log.Error("[Login] No se pudo crear el servicio de login.", ex);
                throw;
            }
        }

        /// <summary>true si el chat puede procesar prompts. Sin servicio de login (arranque incompleto) no se permite.</summary>
        private bool IsLoggedInForChat() => _login != null && _login.IsLoggedIn;

        private string LoginRequiredChatMessage() =>
            "GxBrain requiere iniciar sesión con GitHub. Usa el botón \"Iniciar sesión con GitHub\" del panel.";

        /// <summary>Envía al panel el estado actual del login (nunca incluye el token).</summary>
        private void PushLoginState()
        {
            var panel = _iePanel;
            if (panel == null || _login == null) return;
            var s = _login.Current;
            panel.SendToJs(new
            {
                type = "loginState",
                state = s.State == LoginState.LoggedIn ? "loggedIn" : s.State == LoginState.WaitingForCode ? "waiting" : "loggedOut",
                login = s.Login,
                name = s.Name,
                avatarUrl = s.AvatarUrl,
                userCode = s.UserCode,
                verificationUri = s.VerificationUri,
                validatedOnline = s.ValidatedOnline,
                failure = s.LastFailure
            });
        }

        // Mensajes del panel: loginStart / loginLogout / loginRefresh.
        private void HandleLoginPanelMessage(string type)
        {
            if (_login == null) { Log.Warn("[Login] Mensaje '" + type + "' del panel sin servicio de login."); return; }
            switch (type)
            {
                case "loginStart":
                    // StartLogin hace una llamada de red (código de dispositivo): fuera del hilo de UI del WebBrowser.
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { _login.StartLogin(); PushLoginState(); }
                        catch (Exception ex) { Log.Warn("[Login] loginStart: " + ex.Message); }
                    });
                    break;
                case "loginLogout":
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { _login.Logout(); }
                        catch (Exception ex) { Log.Warn("[Login] loginLogout: " + ex.Message); }
                    });
                    break;
                case "loginCopyCode":
                    // Portapapeles desde el hilo de UI (este mensaje llega por window.external, ya en STA). El código sale
                    // del servicio, no del JS, así el panel no puede copiar texto arbitrario.
                    try
                    {
                        var code = _login.Current.UserCode;
                        if (!string.IsNullOrEmpty(code)) System.Windows.Forms.Clipboard.SetText(code);
                    }
                    catch (Exception ex) { Log.Warn("[Login] No se pudo copiar el código al portapapeles: " + ex.Message); }
                    break;
                default:
                    PushLoginState();
                    break;
            }
        }
    }
}
