using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Fuente única del conjunto de tipos de objeto derivados que se excluyen al resolver un
    /// objeto por nombre sin tipo. La Table se autogenera homónima a la Transaction y, si no se
    /// excluye, tapa a la Transaction al resolver el objeto en foco.
    /// </summary>
    internal static class DerivedObjectTypes
    {
        internal static readonly HashSet<string> Names =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Table" };

        internal static bool IsDerived(KBObject o)
        {
            return o != null && Names.Contains(o.TypeDescriptor?.Name);
        }
    }
}
