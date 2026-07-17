using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class ExecuteResult
    {
        public bool Success { get; set; }
        public List<string> ExecutedTools { get; set; } = new List<string>();
        public string FailedTool { get; set; }
        public bool RolledBack { get; set; }
        public string Error { get; set; }
    }
}
