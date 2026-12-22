using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Validation;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using GxBrain.Nexus.Tools.Tools.LoginTools;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Bloqueo de tools/call mientras no haya sesión de GitHub. Solo las tools de login pasan sin sesión;
    /// initialize sigue respondiendo y tools/list solo publica las de login (McpHttpServer.BuildToolList).
    /// </summary>
    public static class McpLoginGate
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(McpLoginGate));

        /// <summary>
        /// null = la llamada puede seguir. Distinto de null = resultado de texto a devolver al cliente en lugar de ejecutar la tool.
        /// Sin servicio de login (null) se bloquea: falla cerrado (LoginGuard).
        /// </summary>
        public static McpToolCallResult CheckBlocked(ILoginService login, string toolName)
        {
            if (LoginGuard.IsAllowed(login) || LoginToolNames.IsLoginTool(toolName))
                return null;

            Log.Warn($"[Login] tools/call '{toolName}' bloqueada: no hay sesión de GitHub.");
            return new McpToolCallResult
            {
                Content = new List<McpContent> { new McpContent { Type = "text", Text = LoginToolNames.RequiredMessage } },
                IsError = true
            };
        }
    }
}
