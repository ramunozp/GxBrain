using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class KbKnowledgeMeta
    {
        public int TtlHours { get; set; } = 1;
        public Dictionary<string, KbSegmentMeta> Segments { get; set; }
            = new Dictionary<string, KbSegmentMeta>();

        public static KbKnowledgeMeta Default() => new KbKnowledgeMeta
        {
            Segments = new Dictionary<string, KbSegmentMeta>
            {
                ["er-map"]       = new KbSegmentMeta(),
                ["dependencies"] = new KbSegmentMeta(),
                ["history"]      = new KbSegmentMeta(),
                ["architecture"] = new KbSegmentMeta()
            }
        };
    }
}
