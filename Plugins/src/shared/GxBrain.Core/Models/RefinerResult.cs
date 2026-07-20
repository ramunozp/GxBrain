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

        // DryRunResult de la corrida que finalmente validó (IsValid=true) — trae, entre otras cosas,
        // RealDependencyCommits (ver DryRunResult) para que el llamador pueda revertirlos si el usuario
        // rechaza el plan después de todo. Null si Sentinel nunca llegó a validar (IsValid=false).
        public DryRunResult FinalDryRun { get; set; }
    }
}
