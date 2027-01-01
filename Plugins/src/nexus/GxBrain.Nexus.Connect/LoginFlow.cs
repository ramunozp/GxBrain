using System;
using System.Diagnostics;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    /// <summary>
    /// Login con GitHub desde la terminal: pide el código al servidor (device flow), lo muestra, abre el
    /// navegador y espera hasta que se autorice. Usa la misma sesión que el panel y Claude Code.
    /// </summary>
    public static class LoginFlow
    {
        private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);

        public static bool Login(GxBrainApi api)
        {
            var start = api.Post("/login", new JObject());
            if (!start.Ok) { Ui.Error("No se pudo iniciar el login: " + start.Message); return false; }

            var status = (string)start.Body["status"];
            if (status == "logged_in") { Ui.Success($"Ya hay sesión iniciada como {start.Body["login"]}."); return true; }
            if (status != "waiting_for_code") { Ui.Error((string)start.Body["message"] ?? "Login no disponible."); return false; }

            var code = (string)start.Body["userCode"];
            var uri  = (string)start.Body["verificationUri"];
            Console.WriteLine();
            Console.WriteLine("  Inicia sesión con GitHub:");
            Console.WriteLine($"    1. Abre {uri}");
            Console.WriteLine($"    2. Ingresa el código:  {code}");
            var notice = (string)start.Body["notice"];
            if (!string.IsNullOrWhiteSpace(notice)) { Console.WriteLine(); Console.WriteLine("  " + notice); }
            Console.WriteLine();
            TryOpenBrowser(uri);
            Console.Write("  Esperando la autorización (Ctrl+C para cancelar)");

            var deadline = DateTime.UtcNow + MaxWait;
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(PollEvery);
                Console.Write(".");
                var st = api.Get("/login/status");
                if (!st.Ok) continue;
                var s = (string)st.Body["status"];
                if (s == "logged_in") { Console.WriteLine(); Ui.Success($"Sesión iniciada como {st.Body["login"]}."); return true; }
                if (s == "failed" || s == "not_logged_in")
                {
                    Console.WriteLine();
                    Ui.Error((string)st.Body["message"] ?? "El login no se completó.");
                    return false;
                }
            }
            Console.WriteLine();
            Ui.Error("Se agotó el tiempo de espera del login.");
            return false;
        }

        public static bool Logout(GxBrainApi api)
        {
            var r = api.Post("/logout", new JObject());
            if (!r.Ok) { Ui.Error("No se pudo cerrar la sesión: " + r.Message); return false; }
            Ui.Success("Sesión de GitHub cerrada.");
            return true;
        }

        private static void TryOpenBrowser(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri) || !uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception ex) { Console.WriteLine($"  (No se pudo abrir el navegador: {ex.Message})"); }
        }
    }
}
