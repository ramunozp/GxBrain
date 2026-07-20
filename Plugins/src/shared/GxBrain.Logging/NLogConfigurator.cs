using System;
using System.IO;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace GxBrain.Logging
{
    public static class NLogConfigurator
    {
        private static readonly object _lock = new object();
        private static string _currentLogDir;
        private static bool _enabled = true;

        public static string CurrentLogDir => _currentLogDir;

        public static void Reset()
        {
            _currentLogDir = null;
        }

        public static void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            try
            {
                var config = LogManager.Configuration;
                if (config == null) return;
                var level = enabled ? LogLevel.Debug : LogLevel.Off;
                foreach (var rule in config.LoggingRules)
                    rule.SetLoggingLevels(level, LogLevel.Fatal);
                LogManager.ReconfigExistingLoggers();
            }
            catch (Exception ex)
            {
                LogManager.GetLogger("NLogConfigurator").Warn(ex, "SetEnabled falló al reconfigurar los niveles de log.");
            }
        }

        public static void Initialize(string logDirectory)
        {
            lock (_lock)
            {
                if (string.IsNullOrWhiteSpace(logDirectory))
                    throw new ArgumentException("logDirectory no puede ser null o vacío.", nameof(logDirectory));

                logDirectory = logDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (!Directory.Exists(logDirectory))
                    Directory.CreateDirectory(logDirectory);

                _currentLogDir = logDirectory;

                var config = new LoggingConfiguration();

                var fileTarget = new FileTarget("file")
                {
                    FileName = Path.Combine(logDirectory, "GxBrain.${shortdate}.log"),
                    Layout = "${longdate} [${level:uppercase=true}] [${logger}] ${message} ${exception:format=tostring}",
                    ArchiveEvery = FileArchivePeriod.Day,
                    ArchiveNumbering = ArchiveNumberingMode.Rolling,
                    MaxArchiveFiles = 7,
                    ConcurrentWrites = true,
                    KeepFileOpen = false
                };

                config.AddTarget(fileTarget);
                config.AddRule(LogLevel.Debug, LogLevel.Fatal, fileTarget);

                LogManager.Configuration = config;
            }
        }

        public static void InitializeForKb(string kbModelPath)
        {
            string webFolder = Path.Combine(kbModelPath, "web", "GxBrain");
            string logsFolder = Path.Combine(webFolder, "logs");

            try
            {
                if (!Directory.Exists(logsFolder))
                    Directory.CreateDirectory(logsFolder);

                _currentLogDir = logsFolder;

                // Agregar target de KB a la config existente (sin reemplazarla)
                // Así el log del plugin GeneXus siempre recibe todo
                var config = LogManager.Configuration ?? new NLog.Config.LoggingConfiguration();

                var kbTarget = new NLog.Targets.FileTarget("kb_file")
                {
                    FileName          = Path.Combine(logsFolder, "GxBrain.${shortdate}.log"),
                    Layout            = "${longdate} [${level:uppercase=true}] [${logger}] ${message} ${exception:format=tostring}",
                    ArchiveEvery      = NLog.Targets.FileArchivePeriod.Day,
                    ArchiveNumbering  = NLog.Targets.ArchiveNumberingMode.Rolling,
                    MaxArchiveFiles   = 7,
                    ConcurrentWrites  = true,
                    KeepFileOpen      = false
                };

                // Quitar target anterior de KB si existe (evitar duplicados en reaperturas)
                var existing = config.FindTargetByName("kb_file");
                if (existing != null)
                    config.RemoveTarget("kb_file");

                config.AddTarget(kbTarget);
                config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, kbTarget);

                // Quitar el target base (early/Packages-temp): una vez que hay environment activo,
                // los logs van SOLO a {environment}/web/GxBrain/logs — nunca en la carpeta del plugin.
                if (config.FindTargetByName("file") != null)
                    config.RemoveTarget("file");

                LogManager.Configuration = config;
                LogManager.ReconfigExistingLoggers();
            }
            catch (Exception ex)
            {
                NLog.LogManager.GetLogger("NLogConfigurator")
                    .Error(ex, $"InitializeForKb falló — logsFolder='{logsFolder}'");
            }
        }
    }
}
