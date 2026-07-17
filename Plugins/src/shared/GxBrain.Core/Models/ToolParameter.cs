using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Core.Models
{
    public class ToolParameter
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }  // "string", "boolean", "integer", "array"

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("required")]
        public bool Required { get; set; }

        [JsonProperty("enum", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> AllowedValues { get; set; }

        [JsonProperty("default", NullValueHandling = NullValueHandling.Ignore)]
        public object DefaultValue { get; set; }
    }
}
