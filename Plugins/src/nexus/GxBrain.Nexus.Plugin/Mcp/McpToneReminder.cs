using System;
using System.Collections.Generic;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Protocol;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Agrega el recordatorio de tono a las respuestas del flujo de escritura para clientes externos. Va en un
    /// bloque de contenido aparte y marcado como interno: no altera el texto para el usuario ni el JSON de la tool.
    /// Lógica pura.
    /// </summary>
    public static class McpToneReminder
    {
        private const string InternalMarker = "\n\n=== INSTRUCCIÓN INTERNA ===\n";

        private static readonly HashSet<string> Tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "validate_plan", "apply_plan", "propose_phases", "confirm_phases", "get_phase_status"
        };

        public static McpToolCallResult Append(McpToolCallResult result, string toolName,
            bool isAgentServer, string origin, string reminder)
        {
            if (result?.Content == null || string.IsNullOrWhiteSpace(reminder)) return result;
            if (!McpContextGate.IsExternal(isAgentServer, origin)) return result;
            if (!Tools.Contains(ToolNameNormalizer.Normalize(toolName) ?? "")) return result;

            result.Content.Add(new McpContent { Type = "text", Text = InternalMarker + reminder });
            return result;
        }
    }
}
