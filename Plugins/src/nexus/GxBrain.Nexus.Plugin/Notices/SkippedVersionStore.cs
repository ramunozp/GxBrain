using System;
using System.IO;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>Versión que el usuario pidió no volver a ofrecer. Un archivo por usuario: vale para todas las KB.</summary>
    public sealed class SkippedVersionStore
    {
        private static readonly GxLogger Log = GxLogger.For<SkippedVersionStore>();
        private readonly string _path;

        public SkippedVersionStore(string path) { _path = path; }

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GxBrain", "updates", "omitida.txt");

        public string Read()
        {
            try { return File.Exists(_path) ? File.ReadAllText(_path).Trim() : null; }
            catch (Exception ex) { Log.Warn("[Update] No se pudo leer la versión omitida: " + ex.Message); return null; }
        }

        public bool Write(string version)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllText(_path, version);
                return true;
            }
            catch (Exception ex) { Log.Warn("[Update] No se pudo guardar la versión omitida: " + ex.Message); return false; }
        }
    }
}
