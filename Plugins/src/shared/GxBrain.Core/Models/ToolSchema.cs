using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class ToolSchema
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public IReadOnlyList<ToolParameter> Parameters { get; set; }
    }
}
