using System;
using System.Diagnostics;
using System.IO;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Infrastructure
{
    /// <summary>Versión del GeneXus que tiene cargado el plugin (no la de otra instalación del equipo).</summary>
    public static class GeneXusVersion
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GeneXusVersion));

#if GX16
        public const string Major = "16";
#else
        public const string Major = "18";
#endif

        /// <summary>Versión completa del GeneXus en ejecución; si no se puede leer, la mayor para la que se compiló.</summary>
        public static string Current() => FromDirectory(AppDomain.CurrentDomain.BaseDirectory);

        public static string FromDirectory(string programDir)
        {
            try
            {
                var exe = Path.Combine(programDir ?? "", "GeneXus.exe");
                if (!File.Exists(exe)) return Major;
                return Clean(FileVersionInfo.GetVersionInfo(exe).ProductVersion);
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo leer la versión de GeneXus: {ex.Message}");
                return Major;
            }
        }

        /// <summary>Quita el sufijo de compilación («18.0.1.2+abc» → «18.0.1.2»).</summary>
        public static string Clean(string productVersion)
        {
            var version = (productVersion ?? "").Split('+')[0].Trim();
            return version.Length == 0 ? Major : version;
        }
    }
}
