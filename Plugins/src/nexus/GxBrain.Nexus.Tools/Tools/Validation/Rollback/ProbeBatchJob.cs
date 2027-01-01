using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Archivos y hilo del modo por lote. Casos: JSON [{id, acciones, opciones}]. Resultados: una línea JSON
    /// por caso en "&lt;casos&gt;.resultados.jsonl" (al volver a lanzarlo se saltan los ya buenos). Para cortar:
    /// crear "&lt;casos&gt;.parar" o llamar con stop=true.
    /// </summary>
    public sealed class ProbeBatchJob
    {
        private static readonly GxLogger Log = GxLogger.For<ProbeBatchJob>();
        private readonly object _gate = new object();
        private Thread _thread;
        private volatile bool _stopRequested;

        public static string ResultsPath(string casesFile) => casesFile + ".resultados.jsonl";
        public static string StopPath(string casesFile) => casesFile + ".parar";

        public void Stop() => _stopRequested = true;

        public static List<ProbeCase> Pending(string casesJson, IEnumerable<string> resultLines)
        {
            var good = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in resultLines.Where(l => !string.IsNullOrWhiteSpace(l)))
            {
                try
                {
                    var json = JObject.Parse(line);
                    var id = (string)json["Id"];
                    if (id == null) continue;
                    if ((bool?)json["Report"]?["Identical"] == true) good.Add(id);
                    else good.Remove(id);
                }
                catch (JsonException ex)
                {
                    // Línea cortada a medias: ese caso se repite.
                    Log.Warn($"[probe_rollback] Línea de resultados ilegible: {ex.Message}");
                }
            }
            return (JsonConvert.DeserializeObject<List<ProbeCase>>(casesJson) ?? new List<ProbeCase>())
                .Where(c => !good.Contains(c.Id)).ToList();
        }

        /// <summary>false = ya hay un lote corriendo.</summary>
        public bool Start(string casesFile, List<ProbeCase> cases, int blockSize, IRollbackHost host, Action<Action> step)
        {
            lock (_gate)
            {
                if (_thread?.IsAlive == true) return false;
                _stopRequested = false;
                File.Delete(StopPath(casesFile));
                _thread = new Thread(() => Work(casesFile, cases, blockSize, host, step))
                {
                    IsBackground = true,
                    Name = "probe_rollback-lote"
                };
                _thread.Start();
                return true;
            }
        }

        private void Work(string casesFile, List<ProbeCase> cases, int blockSize, IRollbackHost host, Action<Action> step)
        {
            var results = ResultsPath(casesFile);
            Action<object> write = record =>
                File.AppendAllText(results, JsonConvert.SerializeObject(record) + "\n", new UTF8Encoding(false));
            try
            {
                var end = new ProbeBatch(host, step, write,
                    () => _stopRequested || File.Exists(StopPath(casesFile)),
                    text => Log.Info("[probe_rollback] " + text)).Run(cases, blockSize);
                Log.Info($"[probe_rollback] Lote: {end.Motivo}");
            }
            catch (Exception ex)
            {
                Log.Error("[probe_rollback] El lote se interrumpió.", ex);
                try { write(new ProbeBatchEnd { Motivo = "El lote se interrumpió: " + ex.Message }); }
                catch (Exception inner) { Log.Error("[probe_rollback] No se pudo anotar el final del lote.", inner); }
            }
        }
    }
}
