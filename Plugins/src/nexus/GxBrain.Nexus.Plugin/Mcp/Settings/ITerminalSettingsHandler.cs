using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Settings
{
    /// <summary>Respuesta HTTP de un endpoint de configuración por terminal.</summary>
    public sealed class TerminalSettingsResponse
    {
        public int StatusCode { get; set; }
        public object Body { get; set; }

        public static TerminalSettingsResponse Ok(object body) => new TerminalSettingsResponse { StatusCode = 200, Body = body };
        public static TerminalSettingsResponse Error(int status, string message) =>
            new TerminalSettingsResponse { StatusCode = status, Body = new { error = message } };
    }

    /// <summary>
    /// Lo que el servidor MCP necesita del coordinator para los endpoints GET/POST /settings: leer la
    /// configuración actual con sus opciones y aplicar cambios por el mismo camino que el panel.
    /// </summary>
    public interface ITerminalSettingsHandler
    {
        TerminalSettingsResponse GetSettings();
        TerminalSettingsResponse UpdateSettings(JObject changes);
    }
}
