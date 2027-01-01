using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Parts;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// Búsqueda de un atributo entre los atributos DIRECTOS de un nivel. TransactionLevel.GetAttribute
    /// del SDK es recursivo y devolvería el de un subnivel.
    /// </summary>
    public static class TransactionLevelAttributes
    {
        internal static TransactionAttribute Find(TransactionLevel level, string attributeName)
            => FindByName(level.Attributes, a => a.Name, attributeName);

        public static T FindByName<T>(IEnumerable<T> items, Func<T, string> nameOf, string name) where T : class
            => items.FirstOrDefault(i => string.Equals(nameOf(i), name, StringComparison.OrdinalIgnoreCase));
    }
}
