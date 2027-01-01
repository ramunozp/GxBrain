using System;
using System.IO;
using System.Text;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        /// <summary>
        /// Escribe el skill de GxBrain en <c>web\.agents\skills\gxbrain</c> y <c>web\.claude\skills\gxbrain</c> de la KB.
        /// El puerto no va en el skill: se lee de GxBrain\mcp_port.txt. Se llama al arrancar, después de levantar el
        /// MCP. Solo reescribe lo que cambió. Falla sin romper el arranque.
        /// </summary>
        private void WriteKbSkill(string gxBrainDir)
        {
            try
            {
                if (_mcpServer == null || string.IsNullOrEmpty(gxBrainDir)) return;
                var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(webDir)) return;

                var knowledgePath = ComputeKnowledgePath();
                bool gx16 = GxVersionKnowledge.IsGx16;
                string gxtoolsBody = null;
                if (!string.IsNullOrEmpty(knowledgePath))
                {
                    var gxtoolsPath = Path.Combine(knowledgePath, "skill", KbSkillBuilder.GxToolsSkillFile);
                    if (File.Exists(gxtoolsPath)) gxtoolsBody = File.ReadAllText(gxtoolsPath, Encoding.UTF8);
                    else Log.Warn($"[KbSkill] No se encontró {gxtoolsPath}: el skill se escribe sin la guía de tools.");
                }

                var content = KbSkillBuilder.Build(GetAssemblyVersion(), gx16, knowledgePath,
                    KbSkillBuilder.ListKnowledgeFiles(knowledgePath == null ? null : Path.Combine(knowledgePath, "skill"), gx16),
                    KbSkillBuilder.ListKnowledgeFiles(knowledgePath == null ? null : Path.Combine(knowledgePath, "rag"), gx16),
                    gxtoolsBody,
                    GxBrain.Nexus.Tools.Context.PlatformContext.DescribeCurrentKb());

                foreach (var target in KbSkillBuilder.TargetPaths(webDir))
                {
                    if (File.Exists(target) && File.ReadAllText(target, Encoding.UTF8) == content)
                    {
                        Log.Debug($"[KbSkill] Sin cambios: {target}");
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllText(target, content, new UTF8Encoding(false));
                    Log.Info($"[KbSkill] Skill escrito en {target}.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[KbSkill] No se pudo escribir el skill: " + ex.Message);
            }
        }

        /// <summary>
        /// Registra el MCP "gxbrain" en <c>web\.mcp.json</c> de la KB con el puerto real, para que Claude Code se
        /// conecte solo al abrirse en esa carpeta. Conserva los demás servidores; solo reescribe si cambió el puerto.
        /// Si el archivo existente no es JSON válido, no lo toca. Falla sin romper el arranque.
        /// </summary>
        private void WriteClaudeMcpConfig(string gxBrainDir)
        {
            try
            {
                if (_mcpServer == null || string.IsNullOrEmpty(gxBrainDir)) return;
                var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(webDir)) return;

                var target = ClaudeMcpConfig.TargetPath(webDir);
                var existing = File.Exists(target) ? File.ReadAllText(target, Encoding.UTF8) : null;
                string merged;
                try { merged = ClaudeMcpConfig.Merge(existing, _mcpServer.Port); }
                catch (Newtonsoft.Json.JsonException jex)
                {
                    Log.Warn($"[ClaudeMcp] {target} no es JSON válido; no se modifica (Claude no tendrá el MCP gxbrain): {jex.Message}");
                    return;
                }
                if (merged == null)
                {
                    Log.Debug($"[ClaudeMcp] Sin cambios: {target}");
                    return;
                }
                File.WriteAllText(target, merged, new UTF8Encoding(false));
                Log.Info($"[ClaudeMcp] MCP gxbrain registrado en {target} ({ClaudeMcpConfig.Url(_mcpServer.Port)}).");
            }
            catch (Exception ex)
            {
                Log.Warn("[ClaudeMcp] No se pudo escribir .mcp.json: " + ex.Message);
            }
        }

        /// <summary>
        /// Avisa en el Output si un registro local "gxbrain" de Claude Code tapa al <c>.mcp.json</c> de la KB.
        /// <c>.claude.json</c> es personal: solo se lee, no se modifica y su contenido no va al log.
        /// </summary>
        private void WarnClaudeLocalRegistration(string webDir)
        {
            try
            {
                if (_mcpServer == null || string.IsNullOrEmpty(webDir)) return;

                var path = ClaudeLocalRegistration.ConfigPath(
                    Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if (!File.Exists(path)) return;

                string json;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    json = reader.ReadToEnd();

                if (!ClaudeLocalRegistration.ShadowsProjectConfig(json, webDir, _mcpServer.Port)) return;

                WriteOutputLine("GxBrain: Claude Code tiene un registro local antiguo \"gxbrain\" para esta carpeta, que tiene prioridad sobre .mcp.json " +
                    "(otro puerto o sin tiempo de espera suficiente: Claude puede cortar a los 60 s mientras apruebas las diferencias y creer que no se guardó). " +
                    $"Arreglo: abre una terminal en {webDir}, ejecuta 'claude mcp remove gxbrain -s local' y vuelve a entrar a Claude.");
            }
            catch (Exception ex)
            {
                // Solo el tipo: el mensaje podría incluir datos del archivo.
                Log.Warn("[ClaudeMcp] No se pudo revisar el registro local de Claude Code: " + ex.GetType().Name);
            }
        }
    }
}
