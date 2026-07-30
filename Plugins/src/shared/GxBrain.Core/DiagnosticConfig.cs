using System;
using System.IO;

namespace GxBrain.Core
{
    /// <summary>
    /// Switches de aislamiento para diagnosticar bloqueo al cerrar GeneXus.
    /// Lee diagnostic.json desde la carpeta GxBrain del plugin al iniciar.
    /// Todos los flags default = false (comportamiento normal).
    /// </summary>
    public static class DiagnosticConfig
    {
        public static bool DisableCoordinatorStart { get; private set; }

        public static void Load(string gxBrainDir)
        {
            try
            {
                var path = Path.Combine(gxBrainDir, "diagnostic.json");
                if (!File.Exists(path)) return;

                var json = File.ReadAllText(path);

                DisableCoordinatorStart = IsTrue(json, "disableCoordinatorStart");
            }
            catch { /* si falla la lectura, todos los flags quedan false — comportamiento normal */ }
        }

        private static bool IsTrue(string json, string key)
        {
            // acepta "key": true  o  "key":true  (con/sin espacio)
            return json.Contains("\"" + key + "\": true") ||
                   json.Contains("\"" + key + "\":true");
        }
    }
}
