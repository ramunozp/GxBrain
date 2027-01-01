using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Plugin.Mcp;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        /// <summary>
        /// Registra el MCP "gxbrain" en <c>web\opencode.json</c>. En segundo plano: saber la versión de opencode
        /// ejecuta <c>opencode --version</c> y no debe demorar el arranque.
        /// </summary>
        private void WriteOpenCodeTerminalConfig(string gxBrainDir)
        {
            if (_mcpServer == null || string.IsNullOrEmpty(gxBrainDir)) return;
            var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(webDir)) return;
            var chatDir = ComputeChatConfigDir(gxBrainDir);
            int port = _mcpServer.Port;

            Task.Run(() =>
            {
                var target = Path.Combine(webDir, OpenCodeMcpConfig.FileName);
                try
                {
                    var jsonc = target + "c";
                    if (File.Exists(jsonc))
                    {
                        Log.Warn($"[OpenCodeMcp] Existe {jsonc}: no se toca. Agrega ahí el MCP con 'gxbrain.cmd conectar'.");
                        return;
                    }
                    // Sin la entrada propia del chat, la de web le cambiaría el origen: no se escribe.
                    var chatFile = Path.Combine(chatDir, OpenCodeMcpConfig.FileName);
                    if (!File.Exists(chatFile) || !OpenCodeMcpConfig.ChatIsProtected(File.ReadAllText(chatFile, Encoding.UTF8), port))
                    {
                        Log.Warn($"[OpenCodeMcp] {chatFile} no tiene la conexión propia del chat: no se escribe {target}.");
                        return;
                    }
                    int? major = OpenCodeLocator.LocateWithVersion()?.ParsedVersion?.Major;
                    var existing = File.Exists(target) ? File.ReadAllText(target, Encoding.UTF8) : null;
                    var merged = OpenCodeMcpConfig.Merge(existing, port, major);
                    if (merged == null) return;
                    File.WriteAllText(target, merged, new UTF8Encoding(false));
                    Log.Info($"[OpenCodeMcp] MCP gxbrain registrado en {target} (puerto {port}).");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[OpenCodeMcp] No se modificó {target}: {ex.Message}");
                }
            });
        }

        /// <summary>Registra el MCP "gxbrain" en <c>web\.codex\config.toml</c>. Falla sin romper el arranque.</summary>
        private void WriteCodexMcpConfig(string gxBrainDir)
        {
            try
            {
                if (_mcpServer == null || string.IsNullOrEmpty(gxBrainDir)) return;
                var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(webDir)) return;

                var target = CodexMcpConfig.TargetPath(webDir);
                var existing = File.Exists(target) ? File.ReadAllText(target, Encoding.UTF8) : null;
                if (!CodexMcpConfig.TryMerge(existing, _mcpServer.Port, out var merged, out var reason))
                {
                    Log.Warn($"[CodexMcp] {target} no se modifica: {reason}.");
                    return;
                }
                if (merged == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllText(target, merged, new UTF8Encoding(false));
                Log.Info($"[CodexMcp] MCP gxbrain registrado en {target}.");
            }
            catch (Exception ex) { Log.Warn("[CodexMcp] No se pudo escribir config.toml: " + ex.Message); }
        }
    }
}
