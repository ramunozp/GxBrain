using System;
using System.Collections.Generic;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Protocol;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Clientes externos siguen el mismo camino que el chat: sin escrituras sueltas, y apply_plan solo con
    /// el planId de un validate_plan exitoso de este servidor. Lógica pura.
    /// </summary>
    public static class McpExternalWritePolicy
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(McpExternalWritePolicy));

        public const string LooseWriteMessage =
            "Para clientes externos las escrituras van por validate_plan (validación + Sentinel) y apply_plan " +
            "con el planId. Arma las acciones y llama validate_plan.";

        public const string UnvalidatedPlanMessage =
            "apply_plan solo acepta el 'planId' de un validate_plan exitoso, sin 'actions' inline. " +
            "Llama validate_plan con las acciones, muestra el plan al usuario y aplica el planId devuelto.";

        /// <summary>null = la llamada puede seguir; distinto de null = error a devolver sin ejecutar la tool.</summary>
        public static McpToolCallResult CheckBlocked(string toolName, IDictionary<string, object> arguments,
            bool isAgentServer, string origin, Func<string, bool> isValidatedPlan)
        {
            if (!McpContextGate.IsExternal(isAgentServer, origin)) return null;

            var name = ToolNameNormalizer.Normalize(toolName);
            if (string.Equals(name, "apply_plan", StringComparison.OrdinalIgnoreCase))
            {
                var planId = Argument(arguments, "planId");
                if (string.IsNullOrWhiteSpace(Argument(arguments, "actions"))
                    && !string.IsNullOrWhiteSpace(planId)
                    && isValidatedPlan != null && isValidatedPlan(planId))
                    return null;
                return Reject(toolName, UnvalidatedPlanMessage);
            }

            // abort_phases es parte del flujo de fases: cancela, no escribe código nuevo.
            if (string.Equals(name, "abort_phases", StringComparison.OrdinalIgnoreCase)) return null;

            if (!McpContextGate.IsWriteTool(toolName) || McpContextGate.IsReadOnlyCall(toolName, arguments)) return null;

            return Reject(toolName, LooseWriteMessage);
        }

        private static string Argument(IDictionary<string, object> arguments, string key)
        {
            object value = null;
            arguments?.TryGetValue(key, out value);
            return value?.ToString();
        }

        private static McpToolCallResult Reject(string toolName, string message)
        {
            Log.Warn($"[MCP] tools/call '{toolName}' rechazada para cliente externo: {message}");
            return new McpToolCallResult
            {
                Content = new List<McpContent> { new McpContent { Type = "text", Text = message } },
                IsError = true
            };
        }
    }
}
