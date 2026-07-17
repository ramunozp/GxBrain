using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Resultado de <see cref="ContextService.BuildPromptContext"/> y carga que viaja entre módulos
    /// por el REST interno. Los módulos consumen el JSON (metadata); el LLM recibe <see cref="Markdown"/>.
    /// </summary>
    public sealed class ContextEnvelope
    {
        [JsonProperty("detectedObject")]
        public string DetectedObject { get; }

        [JsonProperty("totalBytes")]
        public int TotalBytes { get; }

        [JsonProperty("totalTokensEstim")]
        public int TotalTokensEstim { get; }

        [JsonProperty("sections")]
        public IReadOnlyList<ContextSection> Sections { get; }

        [JsonProperty("markdown")]
        public string Markdown { get; }

        public ContextEnvelope(string detectedObject, int totalBytes, int totalTokensEstim,
            IReadOnlyList<ContextSection> sections, string markdown)
        {
            DetectedObject = detectedObject;
            TotalBytes = totalBytes;
            TotalTokensEstim = totalTokensEstim;
            Sections = sections ?? new List<ContextSection>();
            Markdown = markdown ?? "";
        }

        /// <summary>Serializa el envelope al JSON que viaja por el REST interno.</summary>
        public string ToJson() => JsonConvert.SerializeObject(this, Formatting.Indented);
    }
}
