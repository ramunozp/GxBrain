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
        // Flags originales
        public static bool DisableWebView2         { get; private set; }
        public static bool DisableCoordinatorStart { get; private set; }
        public static bool DisableMcpServer        { get; private set; }
        public static bool DisableServeRunner      { get; private set; }

        // Sub-componentes de WebView2 (activos solo cuando DisableWebView2=false)
        // Permite aislar cuál paso de InitBrowserAsync genera el bloqueo al cerrar GeneXus.
        public static bool DisableEnsureCoreWebView2 { get; private set; } // no llama EnsureCoreWebView2Async → sin msedgewebview2.exe
        public static bool DisableHostObject         { get; private set; } // no registra HostObject (window.external)
        public static bool DisableNavigateToString   { get; private set; } // no carga HTML, browser queda en blanco

        public static void Load(string gxBrainDir)
        {
            try
            {
                var path = Path.Combine(gxBrainDir, "diagnostic.json");
                if (!File.Exists(path)) return;

                var json = File.ReadAllText(path);

                DisableWebView2            = IsTrue(json, "disableWebView2");
                DisableCoordinatorStart    = IsTrue(json, "disableCoordinatorStart");
                DisableMcpServer           = IsTrue(json, "disableMcpServer");
                DisableServeRunner         = IsTrue(json, "disableServeRunner");
                DisableEnsureCoreWebView2  = IsTrue(json, "disableEnsureCoreWebView2");
                DisableHostObject          = IsTrue(json, "disableHostObject");
                DisableNavigateToString    = IsTrue(json, "disableNavigateToString");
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
