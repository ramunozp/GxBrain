using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>
    /// Estado de la actualización de una sesión de GxBrain: consulta (reutilizada 30 minutos), versión omitida y
    /// aviso único para get_context. No descarga ni instala.
    /// </summary>
    public sealed class UpdateService
    {
        private static readonly GxLogger Log = GxLogger.For<UpdateService>();
        private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

        private readonly Func<Task<string>> _fetch;
        private readonly string _current;
        private readonly string _gx;
        private readonly SkippedVersionStore _skipped;
        private readonly Func<DateTime> _utcNow;
        private readonly object _gate = new object();
        private Task<UpdateInfo> _check;
        private DateTime _checkedAt;
        private bool _noticeGiven;

        public UpdateService(Func<Task<string>> fetch, string currentVersion, string gx,
            SkippedVersionStore skipped, Func<DateTime> utcNow = null)
        {
            _fetch = fetch ?? throw new ArgumentNullException(nameof(fetch));
            _skipped = skipped ?? throw new ArgumentNullException(nameof(skipped));
            _current = currentVersion;
            _gx = gx;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>Datos del contrato. Consulta de nuevo si no hay resultado, falló o tiene más de 30 minutos.</summary>
        public async Task<UpdateInfo> GetAsync()
        {
            Task<UpdateInfo> check;
            lock (_gate)
            {
                bool stale = _check == null || (_check.IsCompleted
                    && (_check.Result.Latest == null && _check.Result.Error != null
                        || _utcNow() - _checkedAt > MaxAge));
                if (stale) _check = Task.Run(CheckAsync);
                check = _check;
            }
            return WithSkipped(await check.ConfigureAwait(false));
        }

        /// <summary>
        /// Bloque para get_context: una sola vez y solo si hay versión nueva no omitida. Nunca espera la consulta:
        /// si no terminó devuelve null y sale en la respuesta siguiente.
        /// </summary>
        public string TakeContextNotice()
        {
            lock (_gate)
            {
                if (_noticeGiven || _check == null || !_check.IsCompleted) return null;
                var info = WithSkipped(_check.Result);
                if (!info.Available || info.Skipped) return null;
                _noticeGiven = true;
                return UpdateTexts.ContextBlock(info);
            }
        }

        public bool Skip(string version) => _skipped.Write(version);

        private async Task<UpdateInfo> CheckAsync()
        {
            UpdateInfo info;
            try { info = ReleaseParser.Parse(await _fetch().ConfigureAwait(false), _current, _gx); }
            catch (Exception ex)
            {
                Log.Warn("[Update] No se pudo consultar la última versión: " + ex.Message);
                info = new UpdateInfo { Current = _current, Gx = _gx, Error = "No se pudo consultar la última versión: " + ex.Message };
            }
            AddHostData(info);
            _checkedAt = _utcNow();
            return info;
        }

        // Dentro del IDE, el proceso actual es GeneXus.exe.
        private static void AddHostData(UpdateInfo info)
        {
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    info.GenexusPid = process.Id;
                    info.GenexusExe = process.MainModule.FileName;
                    info.PackagesDir = Path.Combine(Path.GetDirectoryName(info.GenexusExe), "Packages");
                }
            }
            catch (Exception ex) { Log.Warn("[Update] No se pudo leer el proceso de GeneXus: " + ex.Message); }
        }

        private UpdateInfo WithSkipped(UpdateInfo info)
        {
            var copy = info.Copy();
            copy.Skipped = copy.Latest != null && string.Equals(_skipped.Read(), copy.Latest, StringComparison.Ordinal);
            return copy;
        }
    }
}
