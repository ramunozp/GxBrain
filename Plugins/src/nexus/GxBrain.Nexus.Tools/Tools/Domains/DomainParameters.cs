using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>Parámetros de tipo y valores que create_object admite para un Domain.</summary>
    public static class DomainParameters
    {
        public static readonly IReadOnlyList<string> Keys = new[] { "dataType", "length", "decimals", "signed", "enumValues" };

        /// <summary>Error o null. 'spec' queda null si no se pidió tipo ni valores.</summary>
        public static string TryRead(string objectType, IReadOnlyDictionary<string, object> p,
            out DataTypeSpec spec, out List<EnumValueSpec> values)
        {
            spec = null;
            values = null;
            string Read(string key) => p.TryGetValue(key, out var v) ? v?.ToString() : null;
            bool any = false;
            foreach (var key in Keys) any |= !string.IsNullOrWhiteSpace(Read(key));
            if (!any) return null;
            if (!string.Equals(objectType, "Domain", StringComparison.OrdinalIgnoreCase))
                return $"{string.Join(", ", Keys)} solo se aplican a un Domain, no a '{objectType}'.";

            var error = DataTypeSpec.TryParse(Read("dataType"), Read("length"), Read("decimals"), Read("signed"), out var parsed)
                        ?? EnumValueSpec.TryParse(p.TryGetValue("enumValues", out var raw) ? raw : null, out values);
            if (error != null) return error;
            spec = parsed;
            return null;
        }
    }
}
