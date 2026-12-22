using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using GxBrain.Nexus.Tools.Tools.LoginTools;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Bloqueo de tools/call mientras no haya sesión de GitHub. Solo las tools de login pasan sin sesión;
    /// initialize y tools/list no pasan por aquí, así el cliente MCP puede descubrir gxbrain_login.
    /// </summary>
    public static class McpLoginGate
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(McpLoginGate));

        /// <summary>
        /// null = la llamada puede seguir. Distinto de null = resultado de texto a devolver al cliente en lugar de ejecutar la tool.
        /// Sin servicio de login (null) no hay bloqueo.
        /// </summary>
        public static McpToolCallResult CheckBlocked(ILoginService login, string toolName)
        {
            if (login == null || login.IsLoggedIn || LoginToolNames.IsLoginTool(toolName))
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
