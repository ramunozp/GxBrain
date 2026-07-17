using System;
using System.IO;
using GxBrain.Logging;
using Microsoft.Win32;

namespace GxBrain.Nexus.Tools.Infrastructure
{
    public static class GeneXusLocator
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GeneXusLocator));

        private const string EnvVar = "GENEXUS_HOME";
        private const string RegistryKey = @"SOFTWARE\GeneXus\GeneXus18";

        public static string FindProgramDir()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            bool looksLikeDebug = baseDir.Contains(@"\bin\") || baseDir.Contains(@"\obj\");

            if (!looksLikeDebug && !string.IsNullOrWhiteSpace(baseDir))
            {
                Log.Info($"GeneXus detected via BaseDirectory: {baseDir}");
                return baseDir;
            }

            Log.Info($"Debug/build context detected. BaseDirectory='{baseDir}'. Using fallback search.");

            string path = TryFromEnvironment();
            if (path != null) return path;

            path = TryFromRegistry();
            if (path != null) return path;

            path = TryFromKnownPaths();
            if (path != null) return path;

            Log.Warn("No se encontró la instalación de GeneXus 18.");
            return null;
        }

        private static string TryFromEnvironment()
        {
            string val = Environment.GetEnvironmentVariable(EnvVar);
            if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val))
            {
                Log.Info($"GeneXus encontrado via variable de entorno {EnvVar}: {val}");
                return val;
            }
            return null;
        }

        private static string TryFromRegistry()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(RegistryKey))
                {
                    if (key != null)
                    {
                        string val = key.GetValue("InstallDir") as string
                                  ?? key.GetValue("Path") as string;
                        if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val))
                        {
                            Log.Info($"GeneXus encontrado via registro: {val}");
                            return val;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Error leyendo registro para GeneXus: {ex.Message}");
            }
            return null;
        }

        private static string TryFromKnownPaths()
        {
            string[] knownPaths = { @"C:\GeneXus\18" };
            foreach (string path in knownPaths)
            {
                if (Directory.Exists(path) && File.Exists(Path.Combine(path, "Genexus.exe")))
                {
                    Log.Info($"GeneXus encontrado en ruta conocida: {path}");
                    return path;
                }
            }
            return null;
        }
    }
}