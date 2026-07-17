using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Arma el snapshot del contexto (lista de <see cref="KbContextEntry"/> con firma) desde los
    /// metadatos de la KB. La firma cambia si cambian tipo, módulo o referencias del objeto →
    /// permite que <see cref="ContextDiff"/> detecte "modificado". Lógica pura.
    /// </summary>
    public static class SnapshotBuilder
    {
        public static IReadOnlyList<KbContextEntry> Build(IEnumerable<KbObjectInfo> objects)
        {
            return (objects ?? Enumerable.Empty<KbObjectInfo>())
                .Select(o => new KbContextEntry(o.Name, o.Module, o.Type, Signature(o)))
                .ToList();
        }

        public static string Signature(KbObjectInfo o)
        {
            var refs = string.Join(",", (o.References ?? new List<string>()).OrderBy(r => r));
            return o.Type + "|" + o.Module + "|" + refs;
        }
    }
}
