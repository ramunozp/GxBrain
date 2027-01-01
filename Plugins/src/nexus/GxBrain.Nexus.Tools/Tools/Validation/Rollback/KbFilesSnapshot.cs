using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Archivos de la carpeta de la KB (ruta, tamaño, fecha), aparte los que escribe GxBrain.</summary>
    public static class KbFilesSnapshot
    {
        public const string Section = "archivos";
        public const string GxBrainSection = "archivos-gxbrain";
        /// <summary>Lo que GxBrain escribe solo (logs, inventario de contexto y avance de la prueba): no se compara.</summary>
        public const string LogSection = "archivos-gxbrain-registros";
        private static readonly GxLogger Log = GxLogger.For(typeof(KbFilesSnapshot));

        public static bool IsGxBrainFile(string relativePath)
        {
            var path = "/" + relativePath.Replace('\\', '/');
            foreach (var folder in new[] { "/GxBrain/", "/.claude/", "/.agents/", "/.codex/" })
                if (path.IndexOf(folder, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var name = path.Substring(path.LastIndexOf('/') + 1);
            foreach (var own in new[] { ".mcp.json", "opencode.json", "CLAUDE.md", "AGENTS.md", "gxbrain.cmd" })
                if (string.Equals(name, own, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsOwnLog(string relativePath)
        {
            if (!IsGxBrainFile(relativePath)) return false;
            var path = relativePath.Replace('\\', '/');
            var name = path.Substring(path.LastIndexOf('/') + 1);
            // context/: inventario de la KB que GxBrain rehace solo para el contexto de la IA.
            return relativePath.Replace('\\', '/').IndexOf("/GxBrain/context/", StringComparison.OrdinalIgnoreCase) >= 0
                || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("probe-lote", StringComparison.OrdinalIgnoreCase);
        }

        public static void Read(string root, KbSnapshot snapshot)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                snapshot.Failures.Add("Archivos: no se encontró la carpeta de la KB.");
                return;
            }
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(root));
            int prefix = pending.Peek().FullName.TrimEnd('\\', '/').Length + 1;
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                try
                {
                    foreach (var file in dir.GetFiles())
                    {
                        var relative = file.FullName.Substring(prefix);
                        snapshot.Add(IsOwnLog(relative) ? LogSection : IsGxBrainFile(relative) ? GxBrainSection : Section, relative,
                            file.Length.ToString(CultureInfo.InvariantCulture) + " bytes, " +
                            file.LastWriteTimeUtc.ToString("o", CultureInfo.InvariantCulture));
                    }
                    foreach (var child in dir.GetDirectories())
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(child);
                }
                catch (Exception ex)
                {
                    Log.Warn($"[probe_rollback] No se pudo listar '{dir.FullName}': {ex.Message}");
                    snapshot.Failures.Add($"Archivos: no se pudo listar '{dir.FullName}'.");
                }
            }
        }
    }
}
