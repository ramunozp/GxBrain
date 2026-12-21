using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    /// <summary>
    /// Resultado inmutable de la búsqueda: ruta del ejecutable, origen por el que se encontró,
    /// versión parseada (null si no se pudo obtener) y el texto crudo de `--version`.
    /// </summary>
    public sealed class OpenCodeInstall
    {
        public OpenCodeInstall(string path, string origin, Version parsedVersion, string versionText)
        {
            Path = path;
            Origin = origin;
            ParsedVersion = parsedVersion;
            VersionText = versionText;
        }

        /// <summary>Ruta absoluta de opencode.exe.</summary>
        public string Path { get; private set; }

        /// <summary>Origen del hallazgo (env, npm, pnpm, PATH, shim, etc.).</summary>
        public string Origin { get; private set; }

        /// <summary>Versión parseada, o null si no se pudo determinar.</summary>
        public Version ParsedVersion { get; private set; }

        /// <summary>Salida cruda de `--version` (vacía si no se obtuvo).</summary>
        public string VersionText { get; private set; }
    }

    /// <summary>
    /// Única responsable de encontrar opencode.exe (paquete npm @opencode/cli, legado opencode-ai,
    /// pnpm global, PATH y shims .cmd). Sin estado: se resuelve en cada llamada.
    /// Si hay varios ejemplares, elige el de versión más nueva; ante empate, el de mayor prioridad.
    /// </summary>
    public static class OpenCodeLocator
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(OpenCodeLocator));
        public const string EnvVarName = "GXBRAIN_OPENCODE_PATH";
        public const string NotFoundHint = "opencode no encontrado; instale con npm i -g @opencode/cli o defina GXBRAIN_OPENCODE_PATH";
        private const int VersionTimeoutMs = 5000;
        private static readonly Regex VersionRegex = new Regex(@"(\d+(?:\.\d+){0,3})", RegexOptions.Compiled);

        /// <summary>Devuelve la ruta absoluta de opencode.exe (la más nueva) o null si no se encuentra.</summary>
        public static string Locate()
        {
            var found = LocateWithVersion();
            return found == null ? null : found.Path;
        }

        /// <summary>Devuelve ruta y versión de opencode.exe elegido, o null si no se encuentra.</summary>
        public static OpenCodeInstall LocateWithVersion()
        {
            var tried = new List<string>();
            try
            {
                // Override explícito: se usa siempre, sin comparar versiones.
                var env = Environment.GetEnvironmentVariable(EnvVarName);
                if (!string.IsNullOrWhiteSpace(env))
                {
                    tried.Add("env:" + env);
                    if (File.Exists(env))
                    {
                        var envFull = Path.GetFullPath(env);
                        var envText = ReadVersionText(envFull);
                        var envInstall = new OpenCodeInstall(envFull, "env", ParseVersion(envText), envText);
                        Log.Info("[OpenCodeLocator] Usando opencode por " + EnvVarName + ": " + envFull
                                 + (envInstall.ParsedVersion != null ? " (v" + envInstall.ParsedVersion + ")" : " (versión desconocida)"));
                        return envInstall;
                    }
                }

                var candidates = CollectCandidates(tried);
                if (candidates.Count == 0)
                {
                    Log.Warn("[OpenCodeLocator] opencode no encontrado. Rutas probadas: " + string.Join(" | ", tried));
                    return null;
                }

                var installs = new List<OpenCodeInstall>();
                foreach (var c in candidates)
                {
                    var text = ReadVersionText(c.Path);
                    var install = new OpenCodeInstall(c.Path, c.Origin, ParseVersion(text), text);
                    installs.Add(install);
                    Log.Info("[OpenCodeLocator] Candidato: " + c.Path + " → "
                             + (install.ParsedVersion != null ? "v" + install.ParsedVersion : "versión desconocida")
                             + " (" + c.Origin + ")");
                }

                // Mayor versión; ante empate o sin versiones, gana el orden de prioridad (primero en la lista).
                OpenCodeInstall best = null;
                foreach (var inst in installs)
                {
                    if (inst.ParsedVersion == null) continue;
                    if (best == null || inst.ParsedVersion.CompareTo(best.ParsedVersion) > 0) best = inst;
                }
                if (best == null) best = installs[0];

                Log.Info("[OpenCodeLocator] Usando opencode: " + best.Path
                         + (best.ParsedVersion != null ? " (v" + best.ParsedVersion + ")" : " (versión desconocida)"));
                return best;
            }
            catch (Exception ex)
            {
                Log.Error("[OpenCodeLocator] Error buscando opencode", ex);
            }
            return null;
        }

        /// <summary>
        /// Recolecta todos los ejecutables existentes en orden de prioridad, sin duplicados
        /// (comparación de rutas normalizadas, case-insensitive).
        /// </summary>
        private static List<Candidate> CollectCandidates(List<string> tried)
        {
            var result = new List<Candidate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var appData = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(appData))
            {
                var up = Environment.GetEnvironmentVariable("USERPROFILE");
                if (!string.IsNullOrEmpty(up)) appData = Path.Combine(up, "AppData", "Roaming");
            }
            if (!string.IsNullOrEmpty(appData))
            {
                var nm = Path.Combine(appData, "npm", "node_modules");
                AddIfExists(result, seen, tried, Path.Combine(nm, "@opencode", "cli", "bin", "opencode.exe"), "npm");
                AddIfExists(result, seen, tried, Path.Combine(nm, "opencode-ai", "bin", "opencode.exe"), "npm-legado");
            }

            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local))
            {
                var g = Path.Combine(local, "pnpm", "global");
                if (Directory.Exists(g))
                {
                    foreach (var ver in SafeDirs(g))
                    {
                        AddIfExists(result, seen, tried, Path.Combine(ver, "node_modules", "@opencode", "cli", "bin", "opencode.exe"), "pnpm");
                        AddIfExists(result, seen, tried, Path.Combine(ver, "node_modules", "opencode-ai", "bin", "opencode.exe"), "pnpm-legado");
                        // pnpm v10+: global\v11\<hash>\node_modules\...
                        foreach (var hash in SafeDirs(ver))
                        {
                            AddIfExists(result, seen, tried, Path.Combine(hash, "node_modules", "@opencode", "cli", "bin", "opencode.exe"), "pnpm-hash");
                        }
                    }
                }
            }

            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in path.Split(Path.PathSeparator))
            {
                var d = dir.Trim().Trim('"');
                if (string.IsNullOrEmpty(d)) continue;
                try
                {
                    AddIfExists(result, seen, tried, Path.Combine(d, "opencode.exe"), "PATH");
                    var cmd = Path.Combine(d, "opencode.cmd");
                    if (File.Exists(cmd))
                    {
                        var fromCmd = ParseCmdShim(cmd);
                        if (fromCmd != null) AddIfExists(result, seen, tried, fromCmd, "shim " + cmd);
                    }
                }
                catch (Exception ex) { Log.Warn("[OpenCodeLocator] PATH '" + d + "': " + ex.Message); }
            }
            return result;
        }

        private static void AddIfExists(List<Candidate> result, HashSet<string> seen, List<string> tried, string path, string origin)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            tried.Add(origin + ":" + path);
            if (!File.Exists(path)) return;
            var full = Path.GetFullPath(path);
            if (!seen.Add(full)) return;
            result.Add(new Candidate(full, origin));
        }

        private static IEnumerable<string> SafeDirs(string dir)
        {
            try { return Directory.GetDirectories(dir); }
            catch (Exception ex) { Log.Warn("[OpenCodeLocator] " + dir + ": " + ex.Message); return new string[0]; }
        }

        /// <summary>Ejecuta `opencode --version` con timeout. Devuelve el texto de salida o null.</summary>
        private static string ReadVersionText(string exePath)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(VersionTimeoutMs))
                    {
                        Log.Warn("[OpenCodeLocator] --version excedió " + VersionTimeoutMs + " ms: " + exePath);
                        try { p.Kill(); }
                        catch (Exception ex) { Log.Warn("[OpenCodeLocator] no se pudo matar proceso de " + exePath + ": " + ex.Message); }
                        return null;
                    }
                    return (outTask.Result + " " + errTask.Result).Trim();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[OpenCodeLocator] --version falló en " + exePath + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Extrae la versión de un texto tipo "opencode v2.4.2" (tolera prefijo 'v' y sufijos como "-beta").
        /// Devuelve null si no hay número de versión.
        /// </summary>
        internal static Version ParseVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = VersionRegex.Match(text);
            if (!m.Success) return null;
            var parts = m.Groups[1].Value.Split('.');
            var nums = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                if (!int.TryParse(parts[i], out nums[i])) return null;
            }
            if (parts.Length == 1) return new Version(nums[0], 0);
            return new Version(nums[0], nums[1], parts.Length > 2 ? nums[2] : 0, parts.Length > 3 ? nums[3] : 0);
        }

        /// <summary>
        /// Extrae el .exe de un shim .cmd de npm ("%dp0%\node_modules\...\opencode.exe") o de pnpm
        /// ("%~dp0\..\global\...\opencode.exe"). Devuelve null si no hay coincidencia.
        /// </summary>
        private static string ParseCmdShim(string cmdPath)
        {
            try
            {
                var dir = Path.GetDirectoryName(cmdPath);
                foreach (var line in File.ReadAllLines(cmdPath))
                {
                    var m = Regex.Match(line, "\"([^\"]*opencode\\.exe)\"", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    var raw = m.Groups[1].Value;
                    raw = Regex.Replace(raw, "%~?dp0%?", dir + Path.DirectorySeparatorChar, RegexOptions.IgnoreCase);
                    return Path.GetFullPath(raw.Replace('/', '\\').Replace("\\\\", "\\"));
                }
            }
            catch (Exception ex) { Log.Warn("[OpenCodeLocator] shim '" + cmdPath + "': " + ex.Message); }
            return null;
        }

        private sealed class Candidate
        {
            public Candidate(string path, string origin)
            {
                Path = path;
                Origin = origin;
            }

            public string Path { get; private set; }
            public string Origin { get; private set; }
        }
    }
}
