using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Convierte el texto pedido para una propiedad de lista en su valor interno. Acepta el nombre visible sin
    /// distinguir mayúsculas ni espacios ("Combo Box", "combobox") y el valor interno escrito como número ("2").
    /// Función pura: no toca el SDK.
    /// </summary>
    public static class PropertyChoiceResolver
    {
        /// <summary>Un valor de la lista: su valor interno y su texto visible.</summary>
        public readonly struct Choice
        {
            public Choice(object value, string name)
            {
                Value = value;
                Name = name;
            }

            public object Value { get; }
            public string Name { get; }
        }

        /// <summary>Devuelve true y el valor interno si el texto identifica una opción de la lista.</summary>
        public static bool TryResolve(string text, IReadOnlyList<Choice> choices, out object value)
        {
            value = null;
            var wanted = Normalize(text);
            if (wanted.Length == 0 || choices == null) return false;

            // Primero el nombre visible; si no coincide, el valor interno escrito como número.
            foreach (var choice in choices)
                if (Normalize(choice.Name) == wanted) { value = choice.Value; return true; }
            foreach (var choice in choices)
                if (choice.Value != null && Normalize(choice.Value.ToString()) == wanted) { value = choice.Value; return true; }
            return false;
        }

        /// <summary>Mensaje de error con los valores válidos, para cuando el texto no está en la lista.</summary>
        public static string InvalidMessage(string property, string requested, IReadOnlyList<Choice> choices)
        {
            var valid = string.Join(", ", (choices ?? Array.Empty<Choice>())
                .Select(c => $"'{c.Name}' ({c.Value})"));
            return $"'{requested}' no es un valor válido para '{property}'. Valores válidos: {valid}.";
        }

        // Sin espacios ni distinción de mayúsculas: "Combo Box" y "combobox" son el mismo texto.
        private static string Normalize(string text) =>
            new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
    }
}
