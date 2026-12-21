using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GxBrain.Logging;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Models
{
    /// <summary>Resultado de la última prueba de un modelo gratis.</summary>
    public sealed class FreeModelHealthEntry
    {
        public bool Ok { get; set; }
        public DateTime CheckedUtc { get; set; }
        public string Error { get; set; }
    }

    /// <summary>Caché en disco (por usuario) de {modelId → resultado}. Instancia por coordinador, sin estado estático.</summary>
    public sealed class FreeModelHealthCache
    {
        private static readonly GxLogger Log = GxLogger.For<FreeModelHealthCache>();
        public static readonly TimeSpan Ttl = TimeSpan.FromHours(6);

        private readonly string _path;
        private readonly object _lock = new object();
        private Dictionary<string, FreeModelHealthEntry> _entries =
            new Dictionary<string, FreeModelHealthEntry>(StringComparer.Ordinal);

        public FreeModelHealthCache(string path = null)
        {
            _path = path ?? ResolvePath();
            Load();
        }

        // Misma convención que ModelStatsStore: %XDG_DATA_HOME%\gxbrain o %USERPROFILE%\.local\share\gxbrain.
        public static string ResolvePath()
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            string baseDir;
            if (!string.IsNullOrWhiteSpace(xdg)) baseDir = Path.Combine(xdg, "gxbrain");
            else
            {
                var home = Environment.GetEnvironmentVariable("USERPROFILE");
                if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(home)) return null;
                baseDir = Path.Combine(home, ".local", "share", "gxbrain");
            }
            return Path.Combine(baseDir, "free_model_health.json");
        }

        public bool IsFresh(string modelId, DateTime nowUtc)
        {
            lock (_lock) return _entries.TryGetValue(modelId, out var e) && nowUtc - e.CheckedUtc < Ttl;
        }

        /// <summary>IDs con fallo vigente (dentro del TTL). Al vencer dejan de ocultarse y se reintentan.</summary>
        public HashSet<string> FailedIds(DateTime nowUtc)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            lock (_lock)
                foreach (var kv in _entries)
                    if (!kv.Value.Ok && nowUtc - kv.Value.CheckedUtc < Ttl) set.Add(kv.Key);
            return set;
        }

        public string GetError(string modelId)
        {
            lock (_lock) return _entries.TryGetValue(modelId, out var e) && !e.Ok ? e.Error : null;
        }

        /// <summary>Descarta entradas cuyo error es el 401 del serve (marcadas por el bug de contraseña). Devuelve cuántas.</summary>
        public int PurgeServeAuthEntries()
        {
            lock (_lock)
            {
                var keys = new List<string>();
                foreach (var kv in _entries)
                    if (!kv.Value.Ok && FreeModelHealthChecker.IsServeAuthError(kv.Value.Error)) keys.Add(kv.Key);
                foreach (var k in keys) _entries.Remove(k);
                if (keys.Count > 0) Save();
                return keys.Count;
            }
        }

        public void Record(string modelId, bool ok, string error, DateTime nowUtc)
        {
            lock (_lock)
            {
                _entries[modelId] = new FreeModelHealthEntry { Ok = ok, CheckedUtc = nowUtc, Error = ok ? null : error };
                Save();
            }
        }

        private void Load()
        {
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path)) return;
            try
            {
                var d = JsonConvert.DeserializeObject<Dictionary<string, FreeModelHealthEntry>>(File.ReadAllText(_path, Encoding.UTF8));
                if (d != null) _entries = new Dictionary<string, FreeModelHealthEntry>(d, StringComparer.Ordinal);
            }
            catch (Exception ex) { Log.Warn("[FreeModels] No se pudo leer la caché: " + ex.Message); }
        }

        private void Save()
        {
            if (string.IsNullOrEmpty(_path)) return;
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_path, JsonConvert.SerializeObject(_entries, Formatting.Indented), Encoding.UTF8);
            }
            catch (Exception ex) { Log.Warn("[FreeModels] No se pudo guardar la caché: " + ex.Message); }
        }
    }
}
