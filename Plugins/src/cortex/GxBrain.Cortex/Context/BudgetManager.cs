using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Estadísticas de uso del LLM (tokens/costo/ciclos de corrección), agregadas desde el historial
    /// persistido (<see cref="IMemoryService.GetUsageStats"/>). No mide ni limita el tamaño del
    /// contexto que se arma para el LLM — eso lo hacen TokenEstimator/EnvelopeBuilder; BudgetManager
    /// reporta lo que YA se gastó, después de cada llamada.
    /// </summary>
    public class BudgetManager
    {
        private readonly IMemoryService _memory;

        public BudgetManager(IMemoryService memory)
        {
            _memory = memory;
        }

        /// <summary>Uso acumulado de la sesión actual.</summary>
        public UsageStats GetSessionStats(string sessionId)
            => _memory?.GetUsageStats(sessionId) ?? new UsageStats();

        /// <summary>Uso acumulado de toda la KB (todas las sesiones).</summary>
        public UsageStats GetTotalStats()
            => _memory?.GetUsageStats() ?? new UsageStats();

        public static string FormatSummary(UsageStats stats)
        {
            if (stats == null || stats.PromptCount == 0) return "Sin datos de uso todavía.";
            var cycles = stats.AvgCyclesUsed > 0 ? $" · Ciclos de corrección promedio: {stats.AvgCyclesUsed:0.0}" : "";
            return $"Prompts: {stats.PromptCount} · Tokens entrada: {stats.TokensIn:N0} · " +
                   $"Tokens salida: {stats.TokensOut:N0} · Costo: ${stats.CostUsd:0.0000}{cycles}";
        }
    }
}
