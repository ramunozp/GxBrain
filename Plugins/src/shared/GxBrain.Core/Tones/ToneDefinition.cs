using System.Collections.Generic;

namespace GxBrain.Core.Tones
{
    public class ToneDefinition
    {
        public string Id             { get; set; }
        public string DisplayName    { get; set; }
        public string SystemPromptEs { get; set; }
        public string SystemPromptEn { get; set; }
        public string SystemPromptPt { get; set; }
        public Dictionary<string, string> UIes { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> UIen { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> UIpt { get; set; } = new Dictionary<string, string>();
        public List<string> ThinkingPhrases { get; set; } = new List<string>();
        public List<string> ThinkingFallbacks { get; set; } = new List<string>();
    }
}
