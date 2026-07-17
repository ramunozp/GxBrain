using System;

namespace GxBrain.Core.Models
{
    public class KbSegmentMeta
    {
        public DateTime? LastBuild { get; set; }
        public bool Dirty { get; set; } = true;
    }
}
