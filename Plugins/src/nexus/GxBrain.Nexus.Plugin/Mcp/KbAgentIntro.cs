namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Líneas que el bloque administrado de <c>AGENTS.md</c> y <c>CLAUDE.md</c> agrega antes del formato, para
    /// clientes que no cargan el skill ni las instrucciones del MCP.
    /// </summary>
    public static class KbAgentIntro
    {
        public static string Compose(string formatGuide) =>
            "Esta carpeta es de una KB de GeneXus: para leerla o cambiarla usa el servidor MCP `gxbrain`.\n" +
            "Antes de nada, llama a `get_context` con el pedido del usuario.\n" +
            "Todo cambio va por `validate_plan` y `apply_plan`, con la aprobación del usuario.\n" +
            "Guía completa (skill `gxbrain`): `.agents/skills/gxbrain/SKILL.md`.\n\n" +
            formatGuide;
    }
}
