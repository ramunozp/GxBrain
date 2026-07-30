using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Core.Models
{
    public class LlmResponse
    {
        public string Explanation { get; set; }
        public string Warning     { get; set; }
        public TablePayload Table { get; set; }
        public List<ToolCallEntry> Actions { get; set; } = new List<ToolCallEntry>();
        public bool HasActions => Actions != null && Actions.Count > 0;
        public int     TokensIn  { get; set; }
        public int     TokensOut { get; set; }
        public decimal CostUsd   { get; set; }
        public bool FromCache   { get; set; }

        // true cuando el envelope crudo de opencode trae "finish" distinto de "stop" (ej. "unknown")
        // y no hay acciones ni texto útil — el modelo cortó la generación a mitad de camino, esto NO
        // es una conclusión real de "sin cambios que proponer". Ver ParseResponse.
        public bool Truncated { get; set; }

        [JsonProperty("needs_knowledge")]
        public string NeedsKnowledge { get; set; }
    }
}
