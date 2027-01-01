using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Qué borrados de un plan se hacen juntos. GeneXus rechaza borrar uno por uno objetos que se referencian
    /// entre sí, pero acepta borrarlos en una sola operación.
    /// </summary>
    public static class DeleteBatch
    {
        private const string Delete = "delete_object";

        /// <summary>Cantidad de delete_object agrupables desde 'start' (1 = no hay nada que agrupar).</summary>
        public static int Length(IList<ToolCallEntry> actions, int start)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int end = start;
            while (end < actions.Count && IsGroupable(actions[end])
                   && seen.Add(Read(actions[end], "objectType") + ":" + Read(actions[end], "objectName")))
                end++;
            return Math.Max(1, end - start);
        }

        /// <summary>
        /// Une los grupos (por objeto) que solo borran en uno, para que se apliquen en una sola ejecución. Queda
        /// en el lugar del último de ellos: así los cambios que quitan referencias van antes.
        /// </summary>
        public static List<KeyValuePair<(string objType, string objName), List<ToolCallEntry>>> MergeGroups(
            IEnumerable<KeyValuePair<(string objType, string objName), List<ToolCallEntry>>> groups)
        {
            var list = groups.ToList();
            var deletes = list.Where(g => g.Value.Count > 0 && g.Value.All(IsDelete)).ToList();
            if (deletes.Count < 2) return list;

            var merged = new KeyValuePair<(string objType, string objName), List<ToolCallEntry>>(
                (deletes[0].Key.objType, string.Join(", ", deletes.Select(g => g.Key.objName))),
                deletes.SelectMany(g => g.Value).ToList());
            var last = deletes[deletes.Count - 1].Value;
            return list
                .Where(g => ReferenceEquals(g.Value, last) || !deletes.Any(d => ReferenceEquals(d.Value, g.Value)))
                .Select(g => ReferenceEquals(g.Value, last) ? merged : g)
                .ToList();
        }

        private static bool IsDelete(ToolCallEntry action)
            => string.Equals(ToolNameNormalizer.Normalize(action?.Tool), Delete, StringComparison.OrdinalIgnoreCase);

        // Sin confirm la acción falla sola con su mensaje. Carpetas y módulos se borran en el orden del plan.
        private static bool IsGroupable(ToolCallEntry action)
        {
            if (!IsDelete(action) || Read(action, "objectName").Length == 0) return false;
            var type = Read(action, "objectType");
            return string.Equals(Read(action, "confirm"), bool.TrueString, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(type, "Folder", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(type, "Module", StringComparison.OrdinalIgnoreCase);
        }

        private static string Read(ToolCallEntry action, string key)
            => action?.Parameters != null && action.Parameters.TryGetValue(key, out var v) ? v?.ToString()?.Trim() ?? "" : "";
    }
}
