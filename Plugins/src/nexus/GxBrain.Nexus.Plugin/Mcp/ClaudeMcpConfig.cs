using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Entrada "gxbrain" del <c>.mcp.json</c> de la carpeta web de la KB: el archivo de MCP del proyecto que
    /// Claude Code lee solo al abrirse en esa carpeta (la primera vez pide aprobar el servidor). Conserva los
    /// demás servidores y claves del archivo. Solo arma texto: la escritura la hace el coordinador.
    /// </summary>
    public static class ClaudeMcpConfig
    {
        public const string FileName = ".mcp.json";
        public const string ServerName = "gxbrain";

        public static string TargetPath(string webDir) => Path.Combine(webDir, FileName);

        public static string Url(int port) => $"http://localhost:{port}/";

        /// <summary>
        /// Tiempo máximo (ms) que Claude Code espera cada llamada a GxBrain. Sin este campo, un servidor HTTP
        /// tiene 60 s para empezar a responder, y apply_plan de una fase con varias transacciones tarda más:
        /// Claude recibía "The operation timed out" mientras GeneXus seguía aplicando. Es un tope, no una
        /// espera: la respuesta llega apenas GeneXus termina. 10 minutos cubren una fase grande (medido: unos
        /// 20-40 s por transacción); más allá, Claude Code igual corta a los 5 minutos sin respuesta ni progreso.
        /// </summary>
        public const int ToolTimeoutMs = 10 * 60 * 1000;

        /// <summary>
        /// Devuelve el contenido de .mcp.json con la entrada gxbrain apuntando al puerto, o null si el archivo ya
        /// la tiene igual. Lanza <see cref="JsonException"/> si el archivo existente no es JSON válido (no se pisa).
        /// </summary>
        public static string Merge(string existingJson, int port)
        {
            var root = string.IsNullOrWhiteSpace(existingJson) ? new JObject() : JObject.Parse(existingJson);
            if (!(root["mcpServers"] is JObject servers))
            {
                servers = new JObject();
                root["mcpServers"] = servers;
            }

            var wanted = new JObject { ["type"] = "http", ["url"] = Url(port), ["timeout"] = ToolTimeoutMs };
            if (servers[ServerName] is JObject current && JToken.DeepEquals(current, wanted))
                return null;

            servers[ServerName] = wanted;
            return root.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n";
        }
    }
}
