using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Traduce el nombre de propiedad pedido al nombre que el objeto realmente define.</summary>
    public static class PropertyNameResolver
    {
        // Nombres visibles en el IDE cuyo nombre interno en el SDK es distinto.
        private static readonly IReadOnlyDictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "BusinessComponent", "idISBUSINESSCOMPONENT" },
                { "CallProtocol",      "CALL_PROTOCOL" },
                { "SecurityLevel",     "IntegratedSecurityLevel" }
            };

        /// <summary>Nombre definido (el pedido o su alias), o null si el objeto no define ninguno.</summary>
        public static string Resolve(string requested, Func<string, bool> isDefined)
        {
            if (string.IsNullOrWhiteSpace(requested)) return null;
            if (isDefined(requested)) return requested;
            return Aliases.TryGetValue(requested, out var alias) && isDefined(alias) ? alias : null;
        }

        /// <summary>Error con los nombres definidos que se parecen al pedido.</summary>
        public static string UnknownMessage(string requested, string objectLabel, IEnumerable<string> defined)
        {
            var similar = (defined ?? Enumerable.Empty<string>())
                .Where(d => d.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0
                         || requested.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(10).ToList();
            return $"'{objectLabel}' no tiene una propiedad '{requested}'. No se cambió nada." +
                   (similar.Count > 0 ? $" Parecidas: {string.Join(", ", similar)}." : " Usa get_object_properties para ver las disponibles.");
        }
    }
}
