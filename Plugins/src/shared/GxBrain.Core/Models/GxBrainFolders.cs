using System;
using System.IO;
using System.Linq;

namespace GxBrain.Core.Models
{
    /// <summary>
    /// Carpetas de trabajo de GxBrain dentro de la KB: &lt;ambiente&gt;\web\GxBrain (o &lt;KB&gt;\web\GxBrain si la
    /// sesión no trae ambiente). Todo lo que GxBrain guarda en disco va ahí, nunca en los temporales del sistema.
    /// </summary>
    public static class GxBrainFolders
    {
        /// <summary>Nombre de la carpeta de la papelera: los XPZ de los objetos borrados.</summary>
        public const string RecycleBinFolderName = "papelera";

        public static string GxBrainDir(SessionContext session)
        {
            var baseDir = !string.IsNullOrEmpty(session?.EnvironmentPath) ? session.EnvironmentPath : session?.KbPath;
            if (string.IsNullOrEmpty(baseDir)) return null;
            if (!Path.IsPathRooted(baseDir) && !string.IsNullOrEmpty(session.KbPath))
                baseDir = Path.Combine(session.KbPath, baseDir);
            return Path.Combine(baseDir, "web", "GxBrain");
        }

        /// <summary>&lt;GxBrain&gt;\papelera, creada si no existe; null si la sesión no tiene KB.</summary>
        public static string RecycleBinDir(SessionContext session)
        {
            var root = GxBrainDir(session);
            if (root == null) return null;
            var dir = Path.Combine(root, RecycleBinFolderName);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Nombre de archivo de la papelera: aaaammdd-hhmmss_Tipo_Nombre.xpz (sin caracteres inválidos).</summary>
        public static string RecycleBinFileName(DateTime when, string type, string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            string clean(string s) => new string((s ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            return $"{when:yyyyMMdd-HHmmss}_{clean(type)}_{clean(name)}.xpz";
        }
    }
}
