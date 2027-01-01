using System.IO;

namespace GxBrain.Nexus.Connect
{
    /// <summary>
    /// Busca el mcp_port.txt de la KB desde la carpeta actual: la propia carpeta, su subcarpeta GxBrain o
    /// web\GxBrain, y lo mismo subiendo hasta 4 niveles. Así el comando funciona desde la carpeta Web (donde
    /// se abre Claude Code), desde web\GxBrain o desde la carpeta del ambiente.
    /// </summary>
    public static class PortLocator
    {
        public const string PortFileName = "mcp_port.txt";

        /// <summary>Devuelve la ruta del archivo de puerto, o null.</summary>
        public static string FindPortFile(string startDir)
        {
            var dir = string.IsNullOrEmpty(startDir) ? null : new DirectoryInfo(startDir);
            for (int level = 0; dir != null && level <= 4; level++, dir = dir.Parent)
            {
                foreach (var candidate in new[]
                {
                    Path.Combine(dir.FullName, PortFileName),
                    Path.Combine(dir.FullName, "GxBrain", PortFileName),
                    Path.Combine(dir.FullName, "web", "GxBrain", PortFileName)
                })
                {
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        /// <summary>Lee el puerto (solo dígitos). null si no hay archivo o no es un número.</summary>
        public static string ReadPort(string portFile)
        {
            if (string.IsNullOrEmpty(portFile) || !File.Exists(portFile)) return null;
            var p = File.ReadAllText(portFile).Trim();
            return int.TryParse(p, out var n) && n > 0 && n < 65536 ? n.ToString() : null;
        }
    }
}
