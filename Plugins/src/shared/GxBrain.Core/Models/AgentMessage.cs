using System;

namespace GxBrain.Core.Models
{
    public class AgentMessage
    {
        public string Role       { get; set; }
        public string Content    { get; set; }
        public string SessionId  { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public string ActionsJson { get; set; }
        public string Warning     { get; set; }
        public int     TokensIn  { get; set; }
        public int     TokensOut { get; set; }
        public decimal CostUsd   { get; set; }
        public bool    FromCache { get; set; }
    }
}
