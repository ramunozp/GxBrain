using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    /// <summary>Comandos no interactivos: "config get" y "config set &lt;opción&gt; &lt;valor&gt;" (para scripts).</summary>
    public static class ConfigCommands
    {
        public static int Print(GxBrainApi api)
        {
            var state = api.Get("/settings");
            if (!state.Ok) { Ui.Error(state.Message); return 1; }
            var settings = state.Body["settings"] as JObject ?? new JObject();
            bool loggedIn = (bool?)state.Body["login"]?["loggedIn"] ?? false;

            Console.WriteLine();
            Console.WriteLine(loggedIn ? $"  Sesión GitHub: {state.Body["login"]?["user"]}" : "  Sesión GitHub: sin sesión");
            var options = state.Body["options"] as JObject;
            foreach (var s in SettingsCatalog.All)
            {
                Console.WriteLine($"  {s.Key.PadRight(22)} {SettingsCatalog.Display(s, settings[s.Key])}");
                var valid = SettingsCatalog.ValidValues(s, options);
                if (valid != null) Ui.Dim($"  {"".PadRight(22)} valores: {valid}");
            }
            var tone = ToneLine(state.Body);
            if (tone != null) Console.WriteLine($"\n  {tone}");
            Console.WriteLine();
            return 0;
        }

        /// <summary>Línea para el modelo con el tono activo (la arma el servidor); null con el tono default.</summary>
        public static string ToneLine(JObject body)
        {
            var text = (string)body?["toneReminder"];
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        public static int Set(GxBrainApi api, string key, string value)
        {
            var state = api.Get("/settings");
            if (!state.Ok) { Ui.Error(state.Message); return 1; }
            var info = SettingsCatalog.Find(key);
            if (info == null)
            {
                Ui.Error($"'{key}' no se cambia desde la terminal. Opciones: {string.Join(", ", SettingsCatalog.All.Select(s => s.Key))}. " +
                         "El modelo, el esfuerzo y el idioma los maneja tu cliente (Claude Code, opencode).");
                return 1;
            }
            if (info.Key == "readonly" && ConnectValues.IsFalse(value))
                Console.WriteLine("  Confirma el cambio en el diálogo que abre GeneXus...");

            var r = api.Post("/settings", new JObject { [info.Key] = value });
            if (!r.Ok) { Ui.Error(r.Message); return 1; }
            Ui.Success($"{info.Label}: {SettingsCatalog.Display(info, r.Body["settings"]?[info.Key])}");
            var tone = info.Key == "tone" ? ToneLine(r.Body) : null;
            if (tone != null) Console.WriteLine($"  {tone}");
            return 0;
        }
    }

    /// <summary>Lectura de sí/no escrita por el usuario (la validación definitiva la hace el servidor).</summary>
    public static class ConnectValues
    {
        public static bool IsFalse(string v)
        {
            switch ((v ?? "").Trim().ToLowerInvariant())
            {
                case "false": case "0": case "no": case "n": case "off": return true;
                default: return false;
            }
        }
    }
}
