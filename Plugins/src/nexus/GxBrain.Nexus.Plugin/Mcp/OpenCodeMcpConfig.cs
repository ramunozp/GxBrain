using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Se compila en dos ensamblados: en el plugin (público) y, enlazado, en GxBrain.Connect (interno).
#if GXBRAIN_CONNECT
namespace GxBrain.Nexus.Connect
#else
namespace GxBrain.Nexus.Plugin.Mcp
#endif
{
    /// <summary>
    /// Entrada "gxbrain" de un <c>opencode.json</c> de terminal. opencode 2 usa <c>mcp.servers.gxbrain</c> y opencode 1
    /// <c>mcp.gxbrain</c> (1 no arranca con la forma de 2). Conserva el resto del archivo. Solo arma texto.
    /// </summary>
#if GXBRAIN_CONNECT
    internal
#else
    public
#endif
    static class OpenCodeMcpConfig
    {
        public const string FileName = "opencode.json";
        private const string ServerName = "gxbrain";
        private const string OriginHeader = "X-GxBrain-Origin";
        private const int TimeoutMs = 10 * 60 * 1000;

        /// <summary>
        /// Devuelve el contenido nuevo, o null si no hay que cambiar nada. Lanza <see cref="JsonException"/> si el
        /// archivo existente no es JSON válido (los comentarios también: se perderían al reescribir).
        /// </summary>
        /// <param name="majorVersion">Versión mayor de opencode; null si no se sabe (se usa la forma de 1).</param>
        public static string Merge(string existingJson, int port, int? majorVersion)
        {
            var root = Parse(existingJson);
            var before = root.DeepClone();
            if (root["mcp"] != null && !(root["mcp"] is JObject))
                throw new JsonException("La clave \"mcp\" no es un objeto.");
            var mcp = root["mcp"] as JObject;
            if (mcp == null) root["mcp"] = mcp = new JObject();
            var servers = mcp["servers"] as JObject;

            bool native = majorVersion >= 2
                || (majorVersion == null && servers != null && servers.Properties().Any(p => p.Name != ServerName));

            var wanted = new JObject
            {
                ["type"] = "remote",
                ["url"] = $"http://localhost:{port}",
                ["headers"] = new JObject { [OriginHeader] = "terminal" }
            };
            if (native)
            {
                wanted["timeout"] = new JObject { ["catalog"] = TimeoutMs, ["execution"] = TimeoutMs };
                if (servers == null) mcp["servers"] = servers = new JObject();
                mcp.Remove(ServerName);
                servers[ServerName] = wanted;
            }
            else
            {
                wanted["enabled"] = true;
                wanted["timeout"] = TimeoutMs;
                // Resto de una apertura con opencode 2: opencode 1 rechaza "mcp.servers".
                if (servers != null && servers.Properties().All(p => p.Name == ServerName))
                    mcp.Remove("servers");
                mcp[ServerName] = wanted;
            }

            return JToken.DeepEquals(before, root) ? null : Serialize(root);
        }

        /// <summary>Quita gxbrain (las dos formas). Devuelve null si no estaba.</summary>
        public static string Remove(string existingJson)
        {
            var root = Parse(existingJson);
            if (!(root["mcp"] is JObject mcp)) return null;
            bool removed = mcp.Remove(ServerName);
            if (mcp["servers"] is JObject servers && servers.Remove(ServerName))
            {
                removed = true;
                if (!servers.HasValues) mcp.Remove("servers");
            }
            if (!removed) return null;
            if (!mcp.HasValues) root.Remove("mcp");
            return Serialize(root);
        }

        /// <summary>
        /// true si el opencode.json interno del chat define gxbrain con su origen y el puerto actual: al estar en una
        /// subcarpeta de web, esa entrada tapa por nombre a la de <c>web\opencode.json</c>.
        /// </summary>
        public static bool ChatIsProtected(string chatJson, int port)
        {
            var entry = (Parse(chatJson)["mcp"] as JObject)?[ServerName] as JObject;
            return entry != null
                && (string)entry["url"] == $"http://localhost:{port}"
                && (string)(entry["headers"] as JObject)?[OriginHeader] == "chat";
        }

        private static JObject Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new JObject();
            using (var reader = new JsonTextReader(new System.IO.StringReader(json)))
            {
                while (reader.Read())
                    if (reader.TokenType == JsonToken.Comment)
                        throw new JsonException("El archivo tiene comentarios.");
            }
            return JObject.Parse(json);
        }

        private static string Serialize(JObject root)
            => root.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n";
    }
}
