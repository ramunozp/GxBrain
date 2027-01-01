using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Core.Models
{
    public class ToolResult
    {
        [JsonProperty("success")]
        public bool Success { get; private set; }

        [JsonProperty("data", NullValueHandling = NullValueHandling.Ignore)]
        public object Data { get; private set; }

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public string Error { get; private set; }

        [JsonProperty("metadata", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, object> Metadata { get; private set; }

        private ToolResult() { }

        public static ToolResult Ok(object data, Dictionary<string, object> metadata = null)
        {
            return new ToolResult { Success = true, Data = data, Metadata = metadata };
        }

        public static ToolResult Fail(string error)
        {
            return new ToolResult { Success = false, Error = error };
        }

        public static ToolResult NotApplicable(string reason)
        {
            return new ToolResult
            {
                Success = false,
                Error = $"Tool no aplicable: {reason}"
            };
        }

        public string ToJson()
        {
            return JsonConvert.SerializeObject(this, Newtonsoft.Json.Formatting.Indented);
        }
    }
}
