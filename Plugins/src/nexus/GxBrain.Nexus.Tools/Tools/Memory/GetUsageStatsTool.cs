using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Memory
{
    /// <summary>Expone las estadísticas de uso del LLM (BudgetManager) como tool MCP.</summary>
    public class GetUsageStatsTool : KbToolBase
    {
        private readonly IMemoryService _memory;

        public GetUsageStatsTool(IMemoryService memory)
        {
            _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        }

        public override string Name => "get_usage_stats";

        public override string Description =>
            "Retorna estadísticas de uso del LLM: cantidad de prompts, tokens de entrada/salida, costo " +
            "acumulado en USD y ciclos de corrección promedio. Por defecto agrega la sesión actual; con " +
            "scope='kb' agrega todas las sesiones de esta KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("scope", "string",
                "'session' (default, solo esta sesión) o 'kb' (toda la KB, todas las sesiones).", "session")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string scope = GetString(parameters, "scope") ?? "session";
            bool wholeKb = string.Equals(scope, "kb", StringComparison.OrdinalIgnoreCase);

            Log.Info($"[Sesión {session.SessionId}] get_usage_stats scope={scope}.");
            try
            {
                var stats = _memory.GetUsageStats(wholeKb ? null : session.SessionId);
                return ToolResult.Ok(new
                {
                    scope        = wholeKb ? "kb" : "session",
                    promptCount  = stats.PromptCount,
                    tokensIn     = stats.TokensIn,
                    tokensOut    = stats.TokensOut,
                    costUsd      = stats.CostUsd,
                    avgCyclesUsed = stats.AvgCyclesUsed
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_usage_stats.", ex);
                throw;
            }
        }
    }
}
