using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Base
{
    /// <summary>
    /// Cálculo puro para deshacer un alta: cuántos elementos agregó la llamada (los que sobran respecto del
    /// estado previo capturado) y cuáles son (los más nuevos, al final de la colección del SDK).
    /// </summary>
    public static class UndoSurplus
    {
        /// <summary>Elementos agregados desde el estado previo; nunca negativo.</summary>
        public static int Added(int before, int now) => Math.Max(0, now - before);

        /// <summary>Los últimos <paramref name="surplus"/> elementos, en orden: son los que la llamada agregó.</summary>
        public static List<T> Newest<T>(IReadOnlyList<T> items, int surplus)
        {
            if (items == null || surplus <= 0) return new List<T>();
            int take = Math.Min(surplus, items.Count);
            return items.Skip(items.Count - take).ToList();
        }
    }
}
