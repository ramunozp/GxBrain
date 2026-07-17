using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class GxObjectDescriptor
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();
    }
}
