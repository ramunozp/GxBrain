namespace GxBrain.Core.Models
{
    /// <summary>Estadísticas de uso del LLM agregadas sobre uno o varios prompts persistidos.</summary>
    public class UsageStats
    {
        public int PromptCount { get; set; }
        public long TokensIn { get; set; }
        public long TokensOut { get; set; }
        public decimal CostUsd { get; set; }

        /// <summary>Promedio de ciclos de corrección de Sentinel, solo sobre prompts que lo registraron.</summary>
        public double AvgCyclesUsed { get; set; }
    }
}
