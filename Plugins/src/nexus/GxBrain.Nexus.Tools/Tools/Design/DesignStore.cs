using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Persistencia del importador: manifiesto JSON + doc md en {environment activo}/web/GxBrain.</summary>
    public static class DesignStore
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(DesignStore));

        /// <summary>Directorio del environment activo (en vivo). Replica la lógica de ResolveReportDir.</summary>
        public static string ResolveEnvDir()
        {
            var kb = UIServices.KB?.CurrentKB;
            if (kb == null) return null;
            var targetPath = kb.DesignModel?.Environment?.TargetModel?.TargetPath;
            if (!string.IsNullOrEmpty(targetPath))
                return Path.IsPathRooted(targetPath) ? targetPath : Path.Combine(kb.Location ?? string.Empty, targetPath);
            return kb.Location;
        }

        public static void Save(DesignManifest manifest, string docMarkdown)
        {
            var env = ResolveEnvDir();
            if (string.IsNullOrEmpty(env)) throw new InvalidOperationException("No hay environment activo para guardar el diseño.");
            var designsDir = DesignPaths.DesignsDir(env);
            var docsDir    = DesignPaths.DocsDir(env);
            Directory.CreateDirectory(designsDir);
            Directory.CreateDirectory(docsDir);
            File.WriteAllText(DesignPaths.ManifestFile(env, manifest.Name), manifest.ToJson());
            File.WriteAllText(DesignPaths.DocFile(env, manifest.Name), docMarkdown);
        }

        public static DesignManifest Load(string name)
        {
            var env = ResolveEnvDir();
            if (string.IsNullOrEmpty(env)) return null;
            var file = DesignPaths.ManifestFile(env, name);
            return File.Exists(file) ? DesignManifest.FromJson(File.ReadAllText(file)) : null;
        }

        public static List<DesignManifest> LoadAll()
        {
            var env = ResolveEnvDir();
            var dir = env != null ? DesignPaths.DesignsDir(env) : null;
            var result = new List<DesignManifest>();
            if (dir == null || !Directory.Exists(dir)) return result;
            foreach (var f in Directory.GetFiles(dir, "*.json"))
            {
                try { result.Add(DesignManifest.FromJson(File.ReadAllText(f))); }
                catch (Exception ex) { Log.Warn($"[LoadAll] archivo de diseño corrupto '{f}': {ex.Message}."); }
            }
            return result;
        }
    }
}
