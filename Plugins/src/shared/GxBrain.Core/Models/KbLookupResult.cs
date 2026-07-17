using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class KbLookupResult
    {
        public string ObjectName { get; set; }
        public bool Exists { get; set; }
        public List<KbObjectInfo> Instances { get; set; } = new List<KbObjectInfo>();
        public bool HasConflict { get; set; }
        public string ConflictMessage { get; set; }
    }
}
