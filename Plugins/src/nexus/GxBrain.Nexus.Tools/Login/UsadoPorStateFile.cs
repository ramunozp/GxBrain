using System;
using System.Collections.Generic;
using System.IO;
using GxBrain.Logging;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Recuerda, por usuario, el último día en que se avisó al servicio "Usado por". Archivo fuera de la KB
    /// (%APPDATA%\GxBrain\usado-por.json); no contiene tokens.
    /// </summary>
    public sealed class UsadoPorStateFile
    {
        private static readonly GxLogger Log = GxLogger.For<UsadoPorStateFile>();
        private readonly string _path;

        public UsadoPorStateFile(string path = null)
        {
            _path = path ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GxBrain", "usado-por.json");
        }

        public bool WasSent(string login, DateTime day) =>
            Read().TryGetValue(login, out var last) && last == Format(day);

        public void MarkSent(string login, DateTime day)
        {
            try
            {
                var data = Read();
                data[login] = Format(day);
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllText(_path, JsonConvert.SerializeObject(data));
            }
            catch (Exception ex) { Log.Warn("[UsadoPor] No se pudo guardar la fecha del último registro: " + ex.Message); }
        }

        private Dictionary<string, string> Read()
        {
            try
            {
                if (File.Exists(_path))
                {
                    var data = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_path));
                    if (data != null) return new Dictionary<string, string>(data, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) { Log.Warn("[UsadoPor] No se pudo leer la fecha del último registro: " + ex.Message); }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static string Format(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
