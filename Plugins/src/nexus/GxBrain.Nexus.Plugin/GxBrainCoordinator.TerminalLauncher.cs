using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        private const string TerminalLauncherName = "gxbrain.cmd";

        /// <summary>
        /// Escribe <c>web\gxbrain.cmd</c>: lanza GxBrain.Connect.exe desde la instalación del plugin, para usar
        /// <c>gxbrain config</c>, <c>gxbrain login</c>, etc. desde la carpeta Web de la KB (donde se abre Claude Code).
        /// Solo reescribe si cambió. Falla sin romper el arranque.
        /// </summary>
        private void WriteTerminalLauncher(string gxBrainDir)
        {
            try
            {
                if (string.IsNullOrEmpty(gxBrainDir)) return;
                var webDir = Path.GetDirectoryName(gxBrainDir.TrimEnd('\\', '/'));
                var pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(webDir) || string.IsNullOrEmpty(pluginDir)) return;

                var exe = Path.Combine(pluginDir, "GxBrain", "GxBrain.Connect.exe");
                if (!File.Exists(exe))
                {
                    Log.Warn($"[TerminalLauncher] No está {exe}: no se escribe {TerminalLauncherName}.");
                    return;
                }

                var content = "@echo off\r\n" +
                              "rem Generado por GxBrain: configuracion y login por terminal (cmd: gxbrain config | login | logout | --help; PowerShell: .\\gxbrain.cmd ...).\r\n" +
                              $"\"{exe}\" %*\r\n";
                var target = Path.Combine(webDir, TerminalLauncherName);
                if (File.Exists(target) && File.ReadAllText(target, Encoding.Default) == content) return;
                File.WriteAllText(target, content, Encoding.Default);
                Log.Info($"[TerminalLauncher] {target} → {exe}");
            }
            catch (Exception ex) { Log.Warn("[TerminalLauncher] " + ex.Message); }
        }
    }
}
