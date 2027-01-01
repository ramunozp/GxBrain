using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    /// <summary>
    /// Menú interactivo de configuración: muestra las opciones con su valor, permite cambiarlas eligiendo de
    /// una lista y maneja el login con GitHub. Si no hay sesión, ofrece iniciarla primero.
    /// </summary>
    public static class ConfigMenu
    {
        public static int Run(GxBrainApi api, string kbLabel)
        {
            while (true)
            {
                var state = api.Get("/settings");
                if (!state.Ok) { Ui.Error(state.Message); return 1; }

                bool loggedIn = (bool?)state.Body["login"]?["loggedIn"] ?? false;
                var settings = state.Body["settings"] as JObject ?? new JObject();
                var options = state.Body["options"] as JObject;

                Ui.Header("Configuración  ·  " + kbLabel);
                Console.WriteLine(loggedIn
                    ? $"  Sesión GitHub: {state.Body["login"]?["user"]}"
                    : "  Sesión GitHub: sin sesión (para cambiar opciones hay que iniciarla)");
                Console.WriteLine();

                var items = SettingsCatalog.All;
                for (int i = 0; i < items.Count; i++)
                    Console.WriteLine($"   {i + 1}. {items[i].Label.PadRight(40, '.')} {SettingsCatalog.Display(items[i], settings[items[i].Key])}");
                Console.WriteLine();
                Console.WriteLine(loggedIn ? "   L. Cerrar sesión de GitHub" : "   L. Iniciar sesión con GitHub");
                Console.WriteLine("   0. Salir");
                Console.WriteLine();
                Console.Write("  Opción: ");
                var choice = (Console.ReadLine() ?? "0").Trim();

                if (choice == "0" || choice.Length == 0 || choice.Equals("q", StringComparison.OrdinalIgnoreCase)) return 0;
                if (choice.Equals("l", StringComparison.OrdinalIgnoreCase))
                {
                    if (loggedIn) LoginFlow.Logout(api); else LoginFlow.Login(api);
                    Pause();
                    continue;
                }
                if (!int.TryParse(choice, out var n) || n < 1 || n > items.Count) { Ui.Warn("Opción no válida."); Pause(); continue; }

                if (!loggedIn)
                {
                    Ui.Warn("Cambiar opciones requiere sesión de GitHub.");
                    if (!AskYesNo("¿Iniciar sesión ahora?") || !LoginFlow.Login(api)) { Pause(); continue; }
                }

                var info = items[n - 1];
                var value = AskValue(info, settings[info.Key], options);
                if (value == null) continue;   // cancelado

                if (info.Key == "readonly" && value == "false")
                    Console.WriteLine("  Confirma el cambio en el diálogo que abre GeneXus...");
                var r = api.Post("/settings", new JObject { [info.Key] = value });
                if (r.Ok) Ui.Success($"{info.Label}: {SettingsCatalog.Display(info, r.Body["settings"]?[info.Key])}");
                else Ui.Error(r.Message);
                Pause();
            }
        }

        // Devuelve el valor como texto para el servidor, o null si se cancela.
        private static string AskValue(SettingInfo info, JToken current, JObject options)
        {
            Console.WriteLine();
            Console.WriteLine($"  {info.Label}  (actual: {SettingsCatalog.Display(info, current)})");
            if (!string.IsNullOrEmpty(info.Help)) Ui.Dim("  " + info.Help);

            switch (info.Kind)
            {
                case SettingKind.Bool:
                    Console.WriteLine("   1. Sí");
                    Console.WriteLine("   2. No");
                    var b = Prompt("  Elige (Enter = cancelar): ");
                    if (b == "1") return "true";
                    if (b == "2") return "false";
                    return null;

                default:
                    var choices = SettingsCatalog.Choices(info, options);
                    if (choices.Count == 0) { Ui.Warn("El servidor no envió los valores posibles."); return null; }
                    for (int i = 0; i < choices.Count; i++)
                        Console.WriteLine($"   {i + 1}. {choices[i].Value}");
                    var c = Prompt("  Elige (Enter = cancelar): ");
                    if (int.TryParse(c, out var idx) && idx >= 1 && idx <= choices.Count) return choices[idx - 1].Key;
                    if (!string.IsNullOrEmpty(c)) Ui.Warn("Opción no válida.");
                    return null;
            }
        }

        public static bool AskYesNo(string question)
        {
            var a = Prompt($"  {question} (s/n): ");
            return a.Equals("s", StringComparison.OrdinalIgnoreCase) || a.Equals("si", StringComparison.OrdinalIgnoreCase)
                || a.Equals("sí", StringComparison.OrdinalIgnoreCase) || a.Equals("y", StringComparison.OrdinalIgnoreCase);
        }

        private static string Prompt(string text)
        {
            Console.Write(text);
            return (Console.ReadLine() ?? "").Trim();
        }

        private static void Pause()
        {
            Console.WriteLine();
            Console.Write("  Enter para continuar...");
            Console.ReadLine();
        }
    }
}
