using System;
using System.IO;
using System.Reflection;
using Artech.Architecture.Common.Services;
using GxBrain.Nexus.Plugin.Mcp;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Salida por defecto de GeneXus (OutputService.DEFAULTLISTENER en los SDK de GX16 y GX18).
        private const string GeneXusGeneralOutput = "General";

        /// <summary>
        /// Escribe en la ventana Output de GeneXus (GX16 y GX18) que GxBrain está cargado, con la versión y la URL
        /// del MCP. En GX16 no hay menú ni panel, así que es el único indicador visible.
        /// Falla sin romper el arranque.
        /// </summary>
        private void WriteOutputLoadedNotice(string gxBrainDir)
        {
            try
            {
                var version = GetDisplayVersion();
                var webDir = string.IsNullOrEmpty(gxBrainDir) ? null : Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
                var line = _mcpServer != null
                    ? $"GxBrain {version} cargado. MCP: {ClaudeMcpConfig.Url(_mcpServer.Port)} — Sirve cualquier agente de terminal abierto en {webDir} (Claude Code, opencode y Codex se conectan solos; otros: '.\\gxbrain.cmd conectar'). Configuración y login en esa carpeta: '.\\gxbrain.cmd config' (PowerShell) o 'gxbrain config' (cmd)."
                    : $"GxBrain {version} cargado, pero el MCP no arrancó. Revisa {Path.Combine(gxBrainDir ?? "", "logs")}";
                WriteOutputLine(line);
                WarnClaudeLocalRegistration(webDir); // registro local de Claude Code que tapa a .mcp.json
            }
            catch (Exception ex) { Log.Warn("[OutputNotice] " + ex.Message); }
        }

        private void WriteOutputLine(string line)
        {
            DispatchToUi(null, () =>
            {
                try { CommonServices.Output.AddLine(GeneXusGeneralOutput, line); }
                catch (Exception ex) { Log.Warn("[OutputNotice] No se pudo escribir en Output: " + ex.Message); }
            });
            Log.Info("[OutputNotice] " + line);
        }

        // Versión de build (0.1.0.x) desde AssemblyInformationalVersion, sin el sufijo "+hash".
        // AssemblyVersion es fija (11.0.0.0) y no sirve para mostrar.
        private static string GetDisplayVersion()
        {
            try
            {
                var attr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute));
                var v = attr?.InformationalVersion;
                if (string.IsNullOrEmpty(v)) return GetAssemblyVersion();
                var plus = v.IndexOf('+');
                return plus > 0 ? v.Substring(0, plus) : v;
            }
            catch (Exception ex) { Log.Warn("[OutputNotice] GetDisplayVersion: " + ex.Message); return "?"; }
        }
    }
}
