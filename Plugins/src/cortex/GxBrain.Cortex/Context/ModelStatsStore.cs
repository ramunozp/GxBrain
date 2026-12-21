using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GxBrain.Logging;
using Newtonsoft.Json;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Estadísticas de éxito/fallo por modelo LLM, persistidas por MÁQUINA (mismo patrón de carpeta
    /// que <see cref="LearnedErrorsStore"/>) — permite comparar modelos entre sí y detectar drift
    /// (degradación de la tasa de éxito reciente vs. el histórico acumulado) sin tabla SQL nueva y
    /// sin dashboard: todo se consulta grepeando el log [LLM:OBS]/[DRIFT:WARN].
    /// Best-effort: un fallo aquí no debe romper una llamada real al LLM, pero se loguea como Warn.
    /// </summary>
    public static class ModelStatsStore
    {
        // Tamaño de la ventana "reciente" usada para comparar contra el histórico acumulado.
        private const int RecentWindowSize = 20;

        // Si la tasa de éxito reciente cae más de este umbral (puntos porcentuales) por debajo del
        // histórico, se considera drift y se loguea [DRIFT:WARN]. Requiere además un mínimo de
        // llamadas históricas (MinCallsForDrift) para no disparar con muestras chicas.
        private const double DriftThresholdPoints = 15.0;
        private const long MinCallsForDrift = RecentWindowSize * 2;

        private static readonly GxLogger Log = GxLogger.For(typeof(ModelStatsStore));
        private static readonly object _lock = new object();

        private class ModelStat
        {
            public long TotalCalls;
            public long TotalSuccess;
            public long TotalCycles;
            public List<bool> RecentWindow = new List<bool>();
        }

        public static string ResolvePath()
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            string baseDir;
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                baseDir = Path.Combine(xdg, "gxbrain");
            }
            else
            {
                var home = Environment.GetEnvironmentVariable("USERPROFILE");
                if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(home)) return null;
                baseDir = Path.Combine(home, ".local", "share", "gxbrain");
            }
            return Path.Combine(baseDir, "model_stats.json");
        }

        /// <summary>
        /// Registra el resultado de una llamada al LLM para 'model'. Actualiza el histórico
        /// acumulado y la ventana reciente, persiste a disco, y devuelve un mensaje de drift
        /// (no null) si la tasa de éxito reciente cayó por debajo del histórico en más de
        /// <see cref="DriftThresholdPoints"/> puntos — el caller decide cómo loguearlo, así este
        /// store no depende de dónde vive GxLogger fuera de sus propios fallos de IO.
        /// </summary>
        public static string Record(string model, bool success, int cyclesUsed = 0)
        {
            if (string.IsNullOrWhiteSpace(model)) model = "(sin-modelo)";
            var path = ResolvePath();
            if (path == null) return null;

            lock (_lock)
            {
                try
                {
                    var all = Load(path);
                    if (!all.TryGetValue(model, out var stat))
                    {
                        stat = new ModelStat();
                        all[model] = stat;
                    }

                    stat.TotalCalls++;
                    if (success) stat.TotalSuccess++;
                    stat.TotalCycles += cyclesUsed;

                    stat.RecentWindow.Add(success);
                    while (stat.RecentWindow.Count > RecentWindowSize)
                        stat.RecentWindow.RemoveAt(0);

                    Save(path, all);

                    return DetectDrift(model, stat);
                }
                catch (Exception ex)
                {
                    Log.Warn($"[ModelStatsStore] Record('{model}') falló: {ex.Message}.");
                    return null;
                }
            }
        }

        private static string DetectDrift(string model, ModelStat stat)
        {
            if (stat.TotalCalls < MinCallsForDrift) return null;
            if (stat.RecentWindow.Count < RecentWindowSize) return null;

            double historicRate = 100.0 * stat.TotalSuccess / stat.TotalCalls;
            double recentRate = 100.0 * stat.RecentWindow.Count(s => s) / stat.RecentWindow.Count;
            double delta = historicRate - recentRate;

            if (delta < DriftThresholdPoints) return null;

            return $"{{ model={model}, successRateVentana={recentRate:0.0}%, " +
                   $"successRateHistorico={historicRate:0.0}%, delta={delta:0.0}pts, ventana={stat.RecentWindow.Count} }}";
        }

        /// <summary>Snapshot legible de todos los modelos vistos — para diagnóstico manual (grep/lectura de log), no UI.</summary>
        public static string FormatSummary()
        {
            var path = ResolvePath();
            if (path == null) return "Sin ruta de stats disponible.";

            lock (_lock)
            {
                var all = Load(path);
                if (all.Count == 0) return "Sin datos de modelos todavía.";

                var lines = all.Select(kv =>
                {
                    var m = kv.Key;
                    var s = kv.Value;
                    var rate = s.TotalCalls > 0 ? 100.0 * s.TotalSuccess / s.TotalCalls : 0;
                    var avgCycles = s.TotalCalls > 0 ? (double)s.TotalCycles / s.TotalCalls : 0;
                    return $"{m}: calls={s.TotalCalls} successRate={rate:0.0}% avgCycles={avgCycles:0.00}";
                });
                return string.Join(" | ", lines);
            }
        }

        private static Dictionary<string, ModelStat> Load(string path)
        {
            if (!File.Exists(path)) return new Dictionary<string, ModelStat>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var json = File.ReadAllText(path);
                var loaded = JsonConvert.DeserializeObject<Dictionary<string, ModelStat>>(json);
                return loaded ?? new Dictionary<string, ModelStat>(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Warn($"[ModelStatsStore] Load falló, arrancando de cero: {ex.Message}.");
                return new Dictionary<string, ModelStat>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static void Save(string path, Dictionary<string, ModelStat> all)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonConvert.SerializeObject(all, Formatting.Indented));
        }
    }
}
