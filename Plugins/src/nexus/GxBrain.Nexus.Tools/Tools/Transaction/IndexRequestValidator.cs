using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Validación de formato de table_manage_index, sin tocar la KB.</summary>
    public static class IndexRequestValidator
    {
        // Misma regla que aplica el SDK (Artech.Genexus.Common.Objects.Index.RegexValidateName).
        private static readonly Regex NameRule = new Regex("^[_a-zA-Z][a-zA-Z0-9_]*$");

        public static List<string> ParseColumns(string columns)
            => (columns ?? "").Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();

        /// <summary>Devuelve el error de formato, o null si el pedido es correcto.</summary>
        public static string Validate(string action, string indexName, string columns)
        {
            if (action == "list") return null;
            if (action != "create" && action != "drop") return $"Acción desconocida: '{action}'.";

            if (string.IsNullOrWhiteSpace(indexName)) return $"'indexName' es requerido para action='{action}'.";
            if (!NameRule.IsMatch(indexName))
                return $"'{indexName}' no es un nombre de índice válido: usa letras, números y '_', sin empezar con número.";
            if (action == "drop") return null;

            var names = ParseColumns(columns);
            if (names.Count == 0) return "'columns' es requerido para action='create'. Separar atributos por coma.";
            var repeated = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            return repeated == null ? null : $"El atributo '{repeated.Key}' está repetido en 'columns'.";
        }
    }
}
