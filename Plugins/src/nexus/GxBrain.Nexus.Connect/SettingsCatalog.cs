using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    /// <summary>Tipo de valor de una opción, para pedirlo en el menú.</summary>
    public enum SettingKind { Bool, Choice }

    /// <summary>Una opción de configuración: clave del servidor, etiqueta y tipo.</summary>
    public sealed class SettingInfo
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public SettingKind Kind { get; set; }
        public string Help { get; set; }
    }

    /// <summary>
    /// Las opciones que se cambian desde la terminal, iguales en GX16 y GX18, con las mismas claves que
    /// GET/POST /settings. Modelo, esfuerzo e idioma no van: los maneja el cliente (Claude Code, opencode);
    /// lo que solo sirve al chat interno está en el panel. Puro: se prueba sin servidor.
    /// </summary>
    public static class SettingsCatalog
    {
        public static readonly IReadOnlyList<SettingInfo> All = new[]
        {
            new SettingInfo { Key = "readonly",            Label = "Solo lectura",                  Kind = SettingKind.Bool,
                Help = "Sí = GxBrain no aplica cambios en la KB. Desactivarlo pide confirmación en GeneXus." },
            new SettingInfo { Key = "tone",                Label = "Tono",                          Kind = SettingKind.Choice },
            new SettingInfo { Key = "enableLogging",       Label = "Registro en log",               Kind = SettingKind.Bool }
        };

        public static SettingInfo Find(string key)
            => All.FirstOrDefault(s => string.Equals(s.Key, key, System.StringComparison.OrdinalIgnoreCase));

        /// <summary>Valor para mostrar: Sí/No en booleanos, "(vacío)" o el texto.</summary>
        public static string Display(SettingInfo info, JToken value)
        {
            if (value == null || value.Type == JTokenType.Null) return "(vacío)";
            if (info.Kind == SettingKind.Bool && value.Type == JTokenType.Boolean) return (bool)value ? "Sí" : "No";
            var text = value.ToString();
            return string.IsNullOrWhiteSpace(text) ? "(vacío)" : text;
        }

        /// <summary>"id (Nombre), ..." con los valores válidos; null si la opción no tiene lista.</summary>
        public static string ValidValues(SettingInfo info, JObject options)
        {
            if (info.Kind == SettingKind.Bool) return "true (Sí), false (No)";
            var choices = Choices(info, options);
            return choices.Count == 0
                ? null
                : string.Join(", ", choices.Select(c => c.Value == c.Key ? c.Key : $"{c.Key} ({c.Value})"));
        }

        /// <summary>Opciones de una opción de tipo Choice según la respuesta de GET /settings (id, nombre).</summary>
        public static List<KeyValuePair<string, string>> Choices(SettingInfo info, JObject options)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (options == null || info.Key != "tone") return list;
            foreach (var t in options["tones"] as JArray ?? new JArray())
                list.Add(new KeyValuePair<string, string>((string)t["id"], (string)t["name"] ?? (string)t["id"]));
            return list;
        }
    }
}
