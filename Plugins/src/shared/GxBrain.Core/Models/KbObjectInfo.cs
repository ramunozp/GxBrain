using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class KbObjectInfo
    {
        public string ObjectName { get; set; }
        public string Type { get; set; }
        public string Module { get; set; }
        public string Description { get; set; }
        public string Source { get; set; }
        public string Rules { get; set; }
        public List<string> Calls { get; set; } = new List<string>();
        public List<string> CalledBy { get; set; } = new List<string>();
    }
}
