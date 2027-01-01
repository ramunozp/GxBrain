using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>
    /// Propiedades de un Attribute que no viven en la bolsa de propiedades con el nombre del IDE y se
    /// asignan con la API tipada del SDK.
    /// </summary>
    public static class AttributePropertyNames
    {
        private static readonly HashSet<string> Domain = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Domain", "BasedOn", "Based On", "DomainBasedOn", "Domain Based On", "idBasedOn" };

        public static bool IsDomain(string property) => property != null && Domain.Contains(property.Trim());

        public static bool IsFormula(string property) =>
            string.Equals(property?.Trim(), "Formula", StringComparison.OrdinalIgnoreCase);

        /// <summary>Nombre del dominio pedido, sin el prefijo "Domain:" con que lo muestra el IDE.</summary>
        public static string DomainName(string value)
        {
            var name = value?.Trim() ?? string.Empty;
            return name.StartsWith("Domain:", StringComparison.OrdinalIgnoreCase) ? name.Substring(7).Trim() : name;
        }

        /// <summary>true si 'requested' nombra al dominio, con o sin módulo ('Modulo.Dominio' o 'Dominio').</summary>
        public static bool NamesDomain(string requested, string name, string qualifiedName)
        {
            var wanted = DomainName(requested);
            return wanted.Length > 0
                && (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(qualifiedName, wanted, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>true si las dos fórmulas solo difieren en espacios o mayúsculas.</summary>
        public static bool SameFormula(string expected, string actual) =>
            string.Equals(Compact(expected), Compact(actual), StringComparison.OrdinalIgnoreCase);

        private static string Compact(string formula) =>
            string.Concat((formula ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
    }
}
