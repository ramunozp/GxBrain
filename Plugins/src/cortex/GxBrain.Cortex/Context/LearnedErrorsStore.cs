using System;
using System.IO;
using System.Linq;
using System.Text;
using GxBrain.Logging;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Errores reales de GeneXus que Sentinel tuvo que corregir, persistidos por MÁQUINA (no por KB
    /// ni por versión de GeneXus) — para que la lección esté disponible sin importar qué KB o qué
    /// versión de GeneXus (U14, U15, ...) esté usando el plugin en esa máquina. Mismo patrón de
    /// carpeta que ya usa opencode para su propia config (ver GxBrainCoordinator.ResolveOpencodeAuthPath).
    /// Best-effort: un fallo acá no debe romper el flujo de Sentinel, pero se loguea como Warn.
    /// </summary>
    public static class LearnedErrorsStore
    {
        private const int MaxFileChars = 60_000;   // tope duro del archivo en disco
        private const int MaxEntryChars = 400;      // tope por línea guardada

        private static readonly GxLogger Log = GxLogger.For(typeof(LearnedErrorsStore));
        private static readonly object _lock = new object();

        public static string ResolvePath()
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            string baseDir;
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                baseDir = Path.Combine(xdg, "gxbrain");
            }
            else
            {
                var home = Environment.GetEnvironmentVariable("USERPROFILE");
                if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(home)) return null;
                baseDir = Path.Combine(home, ".local", "share", "gxbrain");
            }
            return Path.Combine(baseDir, "learned_errors.md");
        }

        /// <summary>Registra un error real de GeneXus visto por Sentinel (crudo). Deduplicado, best-effort.
        /// Respaldo de RecordRule: se usa cuando no se pudo condensar una regla general.</summary>
        public static void RecordError(string objectType, string errorText) =>
            AppendLine("err", objectType, errorText);

        /// <summary>Registra una regla GENERAL ya condensada (no el error puntual) — preferible a RecordError,
        /// da guía reusable en vez de un mensaje de error crudo. Deduplicado, best-effort.</summary>
        public static void RecordRule(string objectType, string ruleText) =>
            AppendLine("rule", objectType, ruleText);

        private static void AppendLine(string kind, string objectType, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var path = ResolvePath();
            if (path == null) return;

            var entry = Truncate(text.Trim().Replace("\r", " ").Replace("\n", " "), MaxEntryChars);
            var prefix = $"- [{kind}][{objectType ?? "generic"}]";
            var line = $"{prefix} {entry}";

            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));

                    var existing = File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8) : Array.Empty<string>();

                    // Dedupe: si ya hay una línea del mismo tipo+kind muy parecida (primeros 60 chars), no repetir.
                    bool alreadyThere = existing.Any(l =>
                        l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && l.IndexOf(Truncate(entry, 60), StringComparison.OrdinalIgnoreCase) >= 0);
                    if (alreadyThere) return;

                    var lines = existing.Concat(new[] { line }).ToList();

                    // Si se pasa del tope, descartar las más viejas (arriba del archivo) primero.
                    while (string.Join("\n", lines).Length > MaxFileChars && lines.Count > 1)
                        lines.RemoveAt(0);

                    File.WriteAllLines(path, lines, Encoding.UTF8);
                }
                catch (Exception ex) { Log.Warn($"[AppendLine] no se pudo guardar la lección aprendida: {ex.Message}."); }
            }
        }

        /// <summary>Lee las lecciones guardadas para inyectar como contexto adicional. Null si no hay nada.</summary>
        public static string LoadForContext(int maxChars = 8000)
        {
            var path = ResolvePath();
            if (path == null || !File.Exists(path)) return null;

            try
            {
                var content = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(content)) return null;
                return content.Length > maxChars ? content.Substring(content.Length - maxChars) : content;
            }
            catch (Exception ex) { Log.Warn($"[LoadForContext] no se pudieron leer las lecciones aprendidas: {ex.Message}."); return null; }
        }

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "…";
    }
}
