using System;
using System.Linq;
using GxBrain.Nexus.Tools.Tools.Parts;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Diff
{
    /// <summary>Busca el valor de una propiedad en la respuesta de get_object_properties.</summary>
    public static class PropertyValueLookup
    {
        public const string Empty = "(sin valor)";
        public const string Unreadable = "(no se pudo leer el valor actual)";

        /// <summary>Valor de la propiedad; <see cref="Empty"/> si existe sin valor; null si no aparece.</summary>
        public static string Find(JObject data, string property)
        {
            if (data == null || string.IsNullOrWhiteSpace(property)) return null;
            if (data.Property(property) is JProperty exact) return Text(exact.Value);

            var all = (data["allProperties"] as JArray)?.OfType<JObject>().ToList();
            if (all != null)
            {
                JObject Named(string n) => all.FirstOrDefault(
                    p => string.Equals((string)p["name"], n, StringComparison.OrdinalIgnoreCase));
                // El plan puede usar el nombre visible (BusinessComponent) en vez del interno.
                var defined = PropertyNameResolver.Resolve(property, n => Named(n) != null);
                if (defined != null) return Text(Named(defined)["value"]);
            }

            // «name» y «type» de la respuesta son los del objeto, no propiedades.
            return string.Equals(property, "Description", StringComparison.OrdinalIgnoreCase)
                   && data.Property("description") is JProperty description ? Text(description.Value) : null;
        }

        private static string Text(JToken value)
        {
            var text = value?.ToString();
            return string.IsNullOrEmpty(text) ? Empty : text;
        }
    }
}
