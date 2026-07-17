using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Detecta el objeto mencionado en el prompt comparando contra el inventario vivo de la KB.
    /// Prefiere el nombre más largo que aparezca como palabra completa. Lógica pura.
    /// </summary>
    public static class ObjectDetector
    {
        public static string Detect(string prompt, IEnumerable<string> inventoryNames)
        {
            if (string.IsNullOrWhiteSpace(prompt) || inventoryNames == null) return null;

            foreach (var name in inventoryNames
                         .Where(n => !string.IsNullOrWhiteSpace(n))
                         .OrderByDescending(n => n.Length))
            {
                var pattern = $@"\b{Regex.Escape(name)}\b";
                if (Regex.IsMatch(prompt, pattern, RegexOptions.IgnoreCase))
                    return name;
            }
            return null;
        }
    }
}
