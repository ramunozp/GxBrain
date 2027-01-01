using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Connect
{
    /// <summary>Versión mayor del opencode del usuario (<c>opencode --version</c>); null si no se puede saber.</summary>
    internal static class OpenCodeVersion
    {
        public static int? Major()
        {
            try
            {
                var custom = Environment.GetEnvironmentVariable("GXBRAIN_OPENCODE_PATH");
                var exe = string.IsNullOrWhiteSpace(custom) ? "opencode" : "\"" + custom + "\"";
                // Con cmd porque en npm "opencode" es un .cmd.
                var psi = new ProcessStartInfo("cmd.exe", "/s /c \"" + exe + " --version\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(5000)) { p.Kill(); return null; }
                    var m = Regex.Match(output.Result, @"(\d+)\.\d+");
                    return m.Success && int.TryParse(m.Groups[1].Value, out var major) ? major : (int?)null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  No se pudo saber la versión de opencode: " + ex.Message);
                return null;
            }
        }
    }
}
