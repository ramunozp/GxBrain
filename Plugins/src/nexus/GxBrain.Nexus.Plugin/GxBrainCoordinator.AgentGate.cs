using System;

namespace GxBrain.Nexus.Plugin
{
    // Cuándo pueden dispararse los agentes autónomos de KB: "Iniciar chat" en el panel, o un cliente MCP
    // externo (ej. Claude Code) activo hace poco con sesión de GitHub.
    public partial class GxBrainCoordinator
    {
        private static readonly TimeSpan ExternalClientActivityWindow = TimeSpan.FromMinutes(30);

#if GX16
        private bool _agentsOffNoticeLogged;
#endif

        private bool AreAgentsEnabled()
        {
#if GX16
            // GX16: los agentes autónomos los dispara GeneXus (abrir/guardar un objeto, aplicar un plan) sin
            // ninguna terminal detrás, y su modelo sería un opencode interno, que en GX16 no se arma (el único
            // modelo es el del cliente externo, que puede no tener opencode instalado). No corren.
            if (!_agentsOffNoticeLogged)
            {
                _agentsOffNoticeLogged = true;
                Log.Info("[GxBrain] GX16: agentes autónomos de KB desactivados (no hay motor LLM interno).");
            }
            return false;
#else
            if (_chatStartedForAgents) return true;
            if (!IsSessionAllowed()) return false;
            var last = _mcpServer?.LastExternalActivityUtc;
            return last != null && DateTime.UtcNow - last.Value <= ExternalClientActivityWindow;
#endif
        }
    }
}
