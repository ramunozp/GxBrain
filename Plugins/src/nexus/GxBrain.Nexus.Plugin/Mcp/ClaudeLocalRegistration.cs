using System;
using System.IO;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Detecta un registro local "gxbrain" de Claude Code (<c>projects["carpeta"].mcpServers</c> en
    /// <c>.claude.json</c>) que tapa al <c>.mcp.json</c> de la carpeta web: el local tiene prioridad. Solo mira
    /// texto: no lee ni escribe el archivo, y nada de su contenido llega al log (es personal).
    /// </summary>
    public static class ClaudeLocalRegistration
    {
        public const string FileName = ".claude.json";

        /// <summary>Ruta del archivo: en <c>CLAUDE_CONFIG_DIR</c> si está definida; si no, en la carpeta del usuario.</summary>
        public static string ConfigPath(string claudeConfigDir, string userDir) =>
            Path.Combine(string.IsNullOrWhiteSpace(claudeConfigDir) ? userDir : claudeConfigDir, FileName);

        /// <summary>
        /// True si hay un registro local gxbrain para <paramref name="webDir"/> que apunta a otro servidor o puerto,
        /// o que no espera al menos <see cref="ClaudeMcpConfig.ToolTimeoutMs"/>. Sin texto o sin JSON válido: false.
        /// </summary>
        public static bool ShadowsProjectConfig(string claudeJson, string webDir, int port)
        {
            if (string.IsNullOrWhiteSpace(claudeJson) || string.IsNullOrEmpty(webDir)) return false;

            JObject root;
            try { root = JObject.Parse(claudeJson); }
            catch (JsonException)
            {
                // Sin ex.Message: puede citar partes del archivo.
                GxLogger.For(typeof(ClaudeLocalRegistration)).Warn("[ClaudeMcp] .claude.json no es JSON válido; no se revisa el registro local.");
                return false;
            }

            if (!(root["projects"] is JObject projects)) return false;

            var wanted = Normalize(webDir);
            foreach (var project in projects.Properties())
            {
                if (!string.Equals(Normalize(project.Name), wanted, StringComparison.OrdinalIgnoreCase)) continue;
                if (!(project.Value is JObject settings) || !(settings["mcpServers"] is JObject servers)) continue;

                var entry = servers[ClaudeMcpConfig.ServerName];
                if (entry != null && !IsEquivalent(entry as JObject, port)) return true;
            }
            return false;
        }

        // La ruta de la URL no importa: el servidor responde igual en "/" que en "/mcp".
        private static bool IsEquivalent(JObject entry, int port)
        {
            var url = entry?["url"];
            var timeout = entry?["timeout"];
            if (url == null || url.Type != JTokenType.String) return false;
            if (timeout == null || (timeout.Type != JTokenType.Integer && timeout.Type != JTokenType.Float)) return false;

            return Uri.TryCreate((string)url, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttp
                && uri.IsLoopback
                && uri.Port == port
                && (double)timeout >= ClaudeMcpConfig.ToolTimeoutMs;
        }

        private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
    }
}
