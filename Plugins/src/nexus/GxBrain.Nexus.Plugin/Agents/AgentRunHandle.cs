using GxBrain.Nexus.Plugin.Mcp.Runner;

namespace GxBrain.Nexus.Plugin.Agents
{
    /// <summary>
    /// Registro de una corrida de agente en vuelo, para poder cancelarla cuando el usuario ejecuta
    /// <c>/agent off</c>: guarda el contexto de política (para revocarlo), el cliente HTTP que la
    /// ejecuta y el id de sesión actual (cambia en cada fase de una corrida por fases).
    /// </summary>
    internal sealed class AgentRunHandle
    {
        private volatile string _currentSessionId;

        public AgentRunHandle(AgentWriteContext context, OpenCodeHttpClient client, string sessionId)
        {
            Context = context;
            Client = client;
            _currentSessionId = sessionId;
        }

        public AgentWriteContext Context { get; }
        public OpenCodeHttpClient Client { get; set; }

        public string CurrentSessionId
        {
            get => _currentSessionId;
            set => _currentSessionId = value;
        }
    }
}
