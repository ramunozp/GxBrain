using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Mapa global de la KB: métricas por tipo, conteo por módulo y hotspots (más referenciados).</summary>
    public class KbManifest
    {
        public IReadOnlyDictionary<string, int> CountByType { get; }
        public IReadOnlyDictionary<string, int> CountByModule { get; }
        public IReadOnlyList<string> Hotspots { get; }
        public int TotalObjects { get; }

        public KbManifest(IReadOnlyDictionary<string, int> byType, IReadOnlyDictionary<string, int> byModule,
            IReadOnlyList<string> hotspots, int total)
        {
            CountByType = byType;
            CountByModule = byModule;
            Hotspots = hotspots;
            TotalObjects = total;
        }
    }
}
