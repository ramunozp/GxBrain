using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class PromptContext
    {
        public string ObjectType            { get; set; }
        public string ObjectName            { get; set; }
        public string SkillContent          { get; set; }
        public string StructureContent      { get; set; }
        public string RagContent            { get; set; }
        public string ToneSystemPrompt      { get; set; }
        public bool   RagWasTruncated       { get; set; }
        public string KbKnowledgeContent    { get; set; }
        public string HistoryContent        { get; set; }
        public HashSet<string> TypesInGraph { get; set; }

        public string Prompt                    { get; set; }
        public int    MaxLinesRules            { get; set; } = 30;
        public int    MaxLinesSource           { get; set; } = 150;
        public int    MaxAttributesSpecific    { get; set; } = 5;
        public int    MaxAttributesStructural   { get; set; } = 20;

        public string FetchedEvents    { get; set; }
        public string FetchedVariables { get; set; }
        public string FetchedSource    { get; set; }
        public string FetchedRules    { get; set; }
    }
}
