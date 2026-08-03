using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class StructuredPrompt
    {
        public bool Ambiguous { get; set; }
        public string AmbiguityQuestion { get; set; }
        public List<PlannedPhase> Phases { get; set; } = new List<PlannedPhase>();
    }

    public class PlannedPhase
    {
        public int Number { get; set; }
        public string Description { get; set; }
        public List<PlannedTask> Tasks { get; set; } = new List<PlannedTask>();
    }

    public class PlannedTask
    {
        public int Number { get; set; }
        public string Description { get; set; }
        public string Action { get; set; }
        public string ObjectName { get; set; }
        public string ObjectType { get; set; }
    }
}
