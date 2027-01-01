using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Context
{
    /// <summary>Inventario plano de la KB (nombre+tipo+módulo), ordenado por nombre. Lógica pura.</summary>
    public static class InventoryBuilder
    {
        public static IReadOnlyList<KbInventoryItem> Build(IEnumerable<KbObjectInfo> objects)
        {
            return (objects ?? Enumerable.Empty<KbObjectInfo>())
                .Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name))
                .Select(o => new KbInventoryItem(o.Name, o.Type, o.Module))
                .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
