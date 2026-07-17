using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    public static class OpenCodeHelper
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(OpenCodeHelper));

        public static string ExecuteCommand(string command, string workingDirectory = null, int timeoutSeconds = 10)
        {
            var exe     = ResolveExecutablePath("opencode");
            var workDir = !string.IsNullOrEmpty(workingDirectory) ? workingDirectory
                        : Path.GetDirectoryName(typeof(OpenCodeHelper).Assembly.Location);

            Log.Debug($"[OpenCodeHelper] Ejecutando: {exe} {command} (dir={workDir})");

            var psi = new ProcessStartInfo
            {
                FileName               = exe,
                Arguments              = command,
                WorkingDirectory       = workDir,
                UseShellExecute        = false,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                CreateNoWindow         = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            try
            {
                using (var proc = Process.Start(psi))
                {
                    var execSw = Stopwatch.StartNew();

                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();

                    bool completed = proc.WaitForExit(timeoutSeconds * 1000);
                    long elapsedMs = execSw.ElapsedMilliseconds;
                    Log.Info($"[OpenCodeHelper] WaitForExit: completed={completed} elapsedMs={elapsedMs} exitCode={(!completed ? "N/A (killed)" : proc.ExitCode.ToString())}");

                    if (!completed)
                    {
                        try { proc.Kill(); } catch { }
                        throw new TimeoutException($"opencode {command} timeout después de {timeoutSeconds}s");
                    }

                    if (!outTask.Wait(TimeSpan.FromSeconds(5)))
                        Log.Warn($"[OpenCodeHelper] stdout task no completó en 5s tras exit.");
                    if (!errTask.Wait(TimeSpan.FromSeconds(5)))
                        Log.Warn($"[OpenCodeHelper] stderr task no completó en 5s tras exit.");

                    string output = outTask.Result;
                    string error  = errTask.Result;

                    Log.Info($"[OpenCodeHelper] exitCode={proc.ExitCode} stdoutLen={output?.Length ?? 0} stderrLen={error?.Length ?? 0} stderrPreview={Truncate(error, 200)}");

                    if (proc.ExitCode != 0)
                    {
                        Log.Warn($"[OpenCodeHelper] opencode {command} retornó {proc.ExitCode}: {error}");
                        throw new InvalidOperationException($"opencode {command} failed: {error}");
                    }

                    Log.Debug($"[OpenCodeHelper] Output: {output}");
                    return output;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"[OpenCodeHelper] Error ejecutando opencode {command}", ex);
                throw;
            }
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "(empty)";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "...";
        }

        public static string ResolveExecutablePath(string exeName)
        {
            if (Path.IsPathRooted(exeName) && File.Exists(exeName))
                return exeName;

            // Ubicación estándar de npm global en Windows (per-user)
            var userProfile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrEmpty(userProfile))
            {
                var npmExe = Path.Combine(userProfile, "AppData", "Roaming", "npm",
                                          "node_modules", "opencode-ai", "bin", exeName + ".exe");
                if (File.Exists(npmExe))
                    return npmExe;
            }

            Log.Warn($"[OpenCodeHelper] No se encontró '{exeName}' en npm global. Usando nombre literal como fallback.");
            return exeName;
        }
    }
}
