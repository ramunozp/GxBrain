using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class RefinerResult
    {
        public bool IsValid { get; set; }
        public string CorrectedResponse { get; set; }
        public int CyclesUsed { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Corrections { get; set; } = new List<string>();
    }
}
