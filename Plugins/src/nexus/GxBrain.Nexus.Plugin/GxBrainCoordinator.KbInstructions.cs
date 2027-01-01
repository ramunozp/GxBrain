using System;
using System.IO;
using System.Text;
using GxBrain.Core.Formatting;
using GxBrain.Nexus.Plugin.Mcp;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Archivos de instrucciones que los clientes cargan siempre al iniciar una sesión en la carpeta web de
        // la KB: CLAUDE.md (Claude Code) y AGENTS.md (opencode y otros). Llevan el formato de respuesta GxBrain
        // en un bloque propio; lo que el usuario tenga escrito en esos archivos se conserva. Es el respaldo de
        // las instrucciones de MCP, que algunos clientes cortan por largo o pierden al reconectar.
        private static readonly string[] KbInstructionFiles = { "CLAUDE.md", "AGENTS.md" };

        private void WriteKbInstructionFiles(string gxBrainDir)
        {
            if (string.IsNullOrEmpty(gxBrainDir)) return;
            var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(webDir)) return;
            foreach (var file in KbInstructionFiles)
            {
                var path = Path.Combine(webDir, file);
                try
                {
                    var existing = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
                    var updated = ManagedBlock.Upsert(existing, KbAgentIntro.Compose(GxBrainBlocks.FormatGuide()));
                    if (updated == existing) continue;
                    File.WriteAllText(path, updated, new UTF8Encoding(false));
                    Log.Info($"[KbInstructions] Formato GxBrain escrito en {path}.");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[KbInstructions] No se pudo escribir {path}: {ex.Message}");
                }
            }
        }
    }
}
