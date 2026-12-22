using GxBrain.Nexus.Panel;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin
{
    // Rechazo de mensajes del panel sin sesión de GitHub (ver PanelLoginPolicy).
    public partial class GxBrainCoordinator
    {
        /// <summary>true = el mensaje se rechazó (ya se respondió al panel) y no debe procesarse.</summary>
        private bool RejectPanelMessageWithoutLogin(GxBrainIePanel panel, string type, string id)
        {
            if (IsSessionAllowed() || PanelLoginPolicy.IsAllowedWithoutLogin(type)) return false;

            Log.Warn($"[Login] Mensaje '{type}' del panel bloqueado: no hay sesión de GitHub.");
            // El JS queda esperando la respuesta de los mensajes con id: hay que contestar con la forma que espera.
            if (!string.IsNullOrEmpty(id))
            {
                string json;
                switch (type)
                {
                    case "sendPrompt":
                    case "confirmDocsSections": json = BuildPanelJson(LoginRequiredChatMessage(), 0, 0, 0m); break;
                    case "getModel":            json = JsonConvert.SerializeObject(""); break;
                    case "getServeAuth":        json = "{\"password\":\"\"}"; break;
                    default:                    json = JsonConvert.SerializeObject(new { ok = false }); break;
                }
                panel.SendToJs(new { type = "response", id, json });
            }
            PushLoginState();
            return true;
        }
    }
}
