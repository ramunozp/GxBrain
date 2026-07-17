using System;

namespace GxBrain.Core.Models
{
    public class PromptEntry
    {
        public long Id { get; set; }
        public string SessionId { get; set; }
        public string PromptText { get; set; }
        public string ResponseText { get; set; }
        public string ActionsJson { get; set; }
        public string ObjectType { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool IsCompacted { get; set; }

        // ── Estadísticas de uso del LLM (BudgetManager) ──────────────────────
        public int TokensIn { get; set; }
        public int TokensOut { get; set; }
        public decimal CostUsd { get; set; }

        /// <summary>Ciclos de corrección de Sentinel usados para este turno. Null si Sentinel no intervino.</summary>
        public int? CyclesUsed { get; set; }
    }
}
