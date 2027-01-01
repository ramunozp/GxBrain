using System;
using Artech.Architecture.Common.Objects;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Compara el valor pedido para una propiedad con el releído tras guardar.</summary>
    public static class PropertyReadBack
    {
        /// <summary>
        /// Igualdad de valores. En propiedades de lista se compara el valor interno pedido con el releído, nunca el texto.
        /// </summary>
        public static bool Matches(object expected, object actual)
        {
            if (expected == null || actual == null) return expected == null && string.IsNullOrEmpty(actual?.ToString())
                || actual == null && string.IsNullOrEmpty(expected?.ToString());
            if (expected.Equals(actual)) return true;
            if (expected is KBObjectReference e && actual is KBObjectReference a) return Equals(e.EntityKey, a.EntityKey);
            return string.Equals(expected.ToString().Trim(), actual.ToString().Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static string FailMessage(string property, string objectLabel, string detail) =>
            $"La propiedad '{property}' de '{objectLabel}' no se guardó: {detail}.";
    }
}
