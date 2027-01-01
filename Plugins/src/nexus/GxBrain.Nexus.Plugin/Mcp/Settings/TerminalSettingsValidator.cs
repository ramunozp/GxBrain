using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Settings
{
    /// <summary>
    /// Valida y normaliza los cambios de configuración que llegan por terminal (POST /settings). Acepta
    /// valores tipados o como texto ("false", "no") y devuelve un JObject con los tipos que espera
    /// HandleSaveSettings (el mismo método que usa el panel). Puro: se prueba sin GeneXus.
    /// </summary>
    public static class TerminalSettingsValidator
    {
        public const string ReadOnly = "readonly";
        public const string Tone = "tone";
        public const string EnableLogging = "enableLogging";

        /// <summary>Claves admitidas, en el orden en que se muestran. Modelo, esfuerzo e idioma los maneja el cliente de la terminal.</summary>
        public static readonly IReadOnlyList<string> Keys = new[]
        {
            ReadOnly, Tone, EnableLogging
        };

        /// <summary>
        /// Devuelve el JObject normalizado, o null con <paramref name="error"/>. <paramref name="toneIds"/> son los
        /// tonos válidos; <paramref name="toneNames"/> (id → nombre visible) solo enriquece el mensaje de error.
        /// </summary>
        public static JObject Normalize(JObject input, IEnumerable<string> toneIds, out string error,
            IDictionary<string, string> toneNames = null)
        {
            error = null;
            if (input == null || !input.HasValues)
            {
                error = "No hay cambios. Ejemplo: {\"readonly\": false}.";
                return null;
            }

            var result = new JObject();
            foreach (var prop in input.Properties())
            {
                var key = Keys.FirstOrDefault(k => string.Equals(k, prop.Name, StringComparison.OrdinalIgnoreCase));
                if (key == null)
                {
                    error = $"'{prop.Name}' no se cambia desde la terminal. Opciones: {string.Join(", ", Keys)}. " +
                            "El modelo, el esfuerzo y el idioma los maneja el cliente.";
                    return null;
                }
                var text = prop.Value?.Type == JTokenType.Null ? null : prop.Value?.ToString().Trim();

                switch (key)
                {
                    case ReadOnly:
                    case EnableLogging:
                        if (!TryParseBool(text, out var b)) { error = $"'{key}' debe ser true o false (o sí/no)."; return null; }
                        result[key] = b;
                        break;

                    case Tone:
                        var tone = (toneIds ?? Enumerable.Empty<string>())
                            .FirstOrDefault(t => string.Equals(t, text, StringComparison.OrdinalIgnoreCase));
                        if (tone == null) { error = $"Tono '{text}' no existe. Opciones: {Describe(toneIds, toneNames)}."; return null; }
                        result[key] = tone;
                        break;
                }
            }
            return result;
        }

        // "id (Nombre visible), ..." para los mensajes de valor no válido.
        private static string Describe(IEnumerable<string> ids, IDictionary<string, string> names)
            => string.Join(", ", (ids ?? Enumerable.Empty<string>()).Select(id =>
                names != null && names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? $"{id} ({n})" : id));

        public static bool TryParseBool(string text, out bool value)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "true": case "1": case "si": case "sí": case "s": case "yes": case "y": case "on":
                    value = true; return true;
                case "false": case "0": case "no": case "n": case "off":
                    value = false; return true;
                default:
                    value = false; return false;
            }
        }
    }
}
