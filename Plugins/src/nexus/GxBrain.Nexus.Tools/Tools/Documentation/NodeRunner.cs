using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Infrastructure;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Localiza Node.js instalado en el sistema y ejecuta el validador Mermaid
    /// (knowledge/mermaid-validator/validate.mjs) pasándole un JSON por stdin y leyendo el
    /// resultado por stdout. Best-effort: Node.js NO es una dependencia garantizada de GxBrain
    /// (opencode.exe es un binario standalone, no necesita Node del sistema) — si no está
    /// instalado, todo este mecanismo se omite en silencio y el reporte sigue solo con
    /// MermaidSanitizer (regex).
    /// </summary>
    internal static class NodeRunner
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(NodeRunner));

        public static string FindNode()
        {
            var pf   = Environment.GetEnvironmentVariable("ProgramW6432")
                       ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var candidates = new[]
            {
                Path.Combine(pf,   "nodejs", "node.exe"),
                Path.Combine(pf86, "nodejs", "node.exe")
            };
            foreach (var c in candidates)
                if (File.Exists(c)) return c;

            // Fallback: buscar en PATH (igual que 'where node').
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "node.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch (Exception) { /* segmento de PATH inválido, se ignora */ }
            }
            return null;
        }

        /// <summary>npm.cmd vive siempre junto a node.exe en instalaciones estándar de Node.js.</summary>
        private static string FindNpm(string nodeExePath)
        {
            var dir = Path.GetDirectoryName(nodeExePath);
            if (string.IsNullOrEmpty(dir)) return null;
            var npmCmd = Path.Combine(dir, "npm.cmd");
            return File.Exists(npmCmd) ? npmCmd : null;
        }

        /// <summary>
        /// Corre 'npm install' en validatorDir si node_modules todavía no existe — una sola vez
        /// por máquina/instalación, no en cada reporte. Devuelve true si node_modules quedó listo
        /// (ya estaba, o se instaló ahora).
        /// </summary>
        public static bool EnsureDependenciesInstalled(string nodeExePath, string validatorDir)
        {
            var nodeModules = Path.Combine(validatorDir, "node_modules");
            if (Directory.Exists(nodeModules) && File.Exists(Path.Combine(nodeModules, "mermaid", "package.json")))
                return true;

            var npm = FindNpm(nodeExePath);
            if (npm == null)
            {
                Log.Warn("NodeRunner: node.exe encontrado pero no npm.cmd junto a él — se omite la validación Mermaid.");
                return false;
            }

            Log.Info("NodeRunner: instalando dependencias del validador Mermaid (única vez, puede tardar unos segundos)...");
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = npm,
                    Arguments = "install --no-audit --no-fund",
                    WorkingDirectory = validatorDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi))
                {
                    var stderr = proc.StandardError.ReadToEnd();
                    proc.StandardOutput.ReadToEnd();
                    if (!proc.WaitForExit(120000))
                    {
                        try { proc.Kill(); } catch (Exception killEx) { Log.Warn("Kill npm install: " + killEx.Message); }
                        Log.Warn("NodeRunner: 'npm install' excedió 120s — se omite la validación Mermaid.");
                        return false;
                    }
                    if (proc.ExitCode != 0)
                    {
                        Log.Warn($"NodeRunner: 'npm install' terminó con código {proc.ExitCode}. {stderr}");
                        return false;
                    }
                }
                Log.Info("NodeRunner: dependencias del validador Mermaid instaladas.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"NodeRunner: 'npm install' falló. {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Ejecuta validate.mjs pasándole stdinJson por stdin; devuelve el stdout (JSON) o null si
        /// falló por cualquier motivo (best-effort, nunca tira excepción hacia el caller).
        /// </summary>
        public static string RunValidator(string nodeExePath, string validatorDir, string stdinJson)
        {
            try
            {
                var script = Path.Combine(validatorDir, "validate.mjs");
                if (!File.Exists(script)) return null;

                var psi = new ProcessStartInfo
                {
                    FileName = nodeExePath,
                    Arguments = "\"" + script + "\"",
                    WorkingDirectory = validatorDir,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                using (var proc = Process.Start(psi))
                {
                    // ProcessStartInfo.StandardInputEncoding no existe en .NET Framework 4.8 (sí en
                    // .NET Core+) — se escribe UTF-8 sin BOM directo al stream subyacente, así los
                    // acentos/ñ del código de los diagramas llegan bien a Node en vez de mojibake.
                    var utf8NoBom = new UTF8Encoding(false);
                    var bytes = utf8NoBom.GetBytes(stdinJson);
                    proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    proc.StandardInput.BaseStream.Flush();
                    proc.StandardInput.Close();

                    var stdout = proc.StandardOutput.ReadToEnd();
                    var stderr = proc.StandardError.ReadToEnd();

                    if (!proc.WaitForExit(60000))
                    {
                        try { proc.Kill(); } catch (Exception killEx) { Log.Warn("Kill validate.mjs: " + killEx.Message); }
                        Log.Warn("NodeRunner: validate.mjs excedió 60s — se omite la validación.");
                        return null;
                    }
                    if (proc.ExitCode != 0)
                    {
                        Log.Warn($"NodeRunner: validate.mjs terminó con código {proc.ExitCode}. {stderr}");
                        return null;
                    }
                    return stdout;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"NodeRunner: no se pudo ejecutar validate.mjs. {ex.Message}");
                return null;
            }
        }

        /// <summary>Ubica knowledge/mermaid-validator/ dentro del paquete instalado del plugin.</summary>
        public static string ResolveValidatorDir()
        {
            var gxDir = GeneXusLocator.FindProgramDir();
            if (string.IsNullOrEmpty(gxDir)) return null;

            foreach (var packagesFolder in new[] { "Packages", "Addins", "ExternalObjects" })
            {
                var candidate = Path.Combine(gxDir, packagesFolder, "GxBrain", "mermaid-validator");
                if (File.Exists(Path.Combine(candidate, "validate.mjs")))
                    return candidate;
            }
            return null;
        }
    }
}
