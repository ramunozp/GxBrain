using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Core.Models
{
    public class ToolCallEntry
    {
        [JsonProperty("tool")]
        public string Tool { get; set; }

        [JsonProperty("parameters")]
        public Dictionary<string, object> Parameters { get; set; } = new Dictionary<string, object>();
    }
}
