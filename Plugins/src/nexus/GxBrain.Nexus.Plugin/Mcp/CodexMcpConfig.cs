using System;
using System.IO;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Bloque administrado <c>[mcp_servers.gxbrain]</c> de <c>web\.codex\config.toml</c>, entre marcadores de
    /// comentario. Conserva el resto del archivo. Solo arma texto.
    /// </summary>
    public static class CodexMcpConfig
    {
        public const string Begin = "# >>> GxBrain (administrado: no editar) >>>";
        public const string End = "# <<< GxBrain <<<";

        public static string TargetPath(string webDir) => Path.Combine(webDir, ".codex", "config.toml");

        /// <summary>
        /// false si no se puede tocar el archivo (motivo en <paramref name="reason"/>). true con
        /// <paramref name="merged"/> null si ya está al día.
        /// </summary>
        public static bool TryMerge(string existing, int port, out string merged, out string reason)
        {
            merged = null;
            reason = null;
            var text = existing ?? "";
            var nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var block = string.Join(nl, Begin,
                "[mcp_servers.gxbrain]",
                $"url = \"http://localhost:{port}/\"",
                "http_headers = { \"X-GxBrain-Origin\" = \"terminal\" }",
                "tool_timeout_sec = 600",
                End);

            int start = text.IndexOf(Begin, StringComparison.Ordinal);
            int end = start < 0 ? -1 : text.IndexOf(End, start, StringComparison.Ordinal);
            if (start >= 0 && end < 0) { reason = "el bloque de GxBrain no tiene marcador de cierre"; return false; }

            var before = start < 0 ? text : text.Substring(0, start);
            var after = start < 0 ? "" : text.Substring(end + End.Length);
            if (DefinesGxBrain(before + nl + after)) { reason = "ya define mcp_servers.gxbrain (o mcp_servers en línea) fuera del bloque de GxBrain"; return false; }

            string result;
            if (start >= 0) result = before + block + after;
            else if (text.Length == 0) result = block + nl;
            else result = text + (text.EndsWith("\n") ? nl : nl + nl) + block + nl;

            if (result != text) merged = result;
            return true;
        }

        // Recorre las líneas siguiendo la tabla actual; salta el contenido de las cadenas multilínea.
        private static bool DefinesGxBrain(string toml)
        {
            var table = "";
            string openString = null;
            foreach (var raw in toml.Split('\n'))
            {
                var line = raw.Trim();
                if (openString != null)
                {
                    if (line.Contains(openString)) openString = null;
                    continue;
                }
                if (line.Length == 0 || line[0] == '#') continue;

                if (line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close < 0) continue;
                    table = Normalize(line.Substring(0, close).TrimStart('['));
                    if (line.StartsWith("[[", StringComparison.Ordinal) && table == "mcp_servers") return true;
                    if (IsGxBrain(table)) return true;
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    var key = Normalize(line.Substring(0, eq));
                    var full = table.Length == 0 ? key : table + "." + key;
                    if (full == "mcp_servers" || IsGxBrain(full)) return true;
                }
                foreach (var quote in new[] { "\"\"\"", "'''" })
                    if (Regex.Matches(line, quote).Count % 2 == 1) { openString = quote; break; }
            }
            return false;
        }

        private static string Normalize(string key)
            => Regex.Replace(key, "[\\s\"']", "");

        private static bool IsGxBrain(string path)
            => path == "mcp_servers.gxbrain" || path.StartsWith("mcp_servers.gxbrain.", StringComparison.Ordinal);
    }
}
