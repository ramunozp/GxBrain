using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Cortex.Context
{
    /// <summary>Construye el <see cref="KbManifest"/> desde los metadatos de la KB. Lógica pura.</summary>
    public static class ManifestBuilder
    {
        public static KbManifest Build(IEnumerable<KbObjectInfo> objects, int hotspotTop = 10)
        {
            var list = (objects ?? Enumerable.Empty<KbObjectInfo>()).ToList();

            var byType = list.GroupBy(o => o.Type).ToDictionary(g => g.Key, g => g.Count());
            var byModule = list.GroupBy(o => o.Module ?? "").ToDictionary(g => g.Key, g => g.Count());

            var refCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in list)
                foreach (var r in o.References ?? new List<string>())
                    refCount[r] = (refCount.TryGetValue(r, out var c) ? c : 0) + 1;

            var hotspots = refCount
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Take(hotspotTop)
                .Select(kv => kv.Key)
                .ToList();

            return new KbManifest(byType, byModule, hotspots, list.Count);
        }
    }
}
