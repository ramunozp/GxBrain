namespace GxBrain.Core.Tools
{
    /// <summary>
    /// opencode antepone el nombre del server MCP a los nombres de tools (ej "gxbrain_get_kb_info").
    /// Normalizar UNA vez en la puerta de entrada (ParseResponse) para que el panel y los engines
    /// vean siempre el nombre limpio del registry.
    /// </summary>
    public static class ToolNameNormalizer
    {
        // opencode usa "servers_" en algunas builds y "{mcpName}_" en otras. Cubrir ambos.
        private static readonly string[] Prefixes = { "servers_", "gxbrain_" };

        public static string Normalize(string tool)
        {
            if (tool == null) return null;
            foreach (var p in Prefixes)
                if (tool.StartsWith(p))
                    return tool.Substring(p.Length);
            return tool;
        }
    }
}
