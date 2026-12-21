using System;

namespace GxBrain.Nexus.Plugin.Agents
{
    /// <summary>
    /// Contexto de UNA corrida de agente autónomo: quién es, qué objeto lo disparó y si propone
    /// código comentado. Se crea en RunAgentCore, se le entrega al servidor MCP dedicado de esa
    /// corrida y a la política de escritura (<see cref="AgentWritePolicy"/>). Es de instancia (no
    /// estático): cada corrida tiene el suyo.
    /// </summary>
    public sealed class AgentWriteContext
    {
        // Se pone en true cuando el usuario desactiva el agente (/agent off) con la corrida en vuelo:
        // a partir de ese momento la política rechaza cualquier escritura de este contexto.
        private volatile bool _revoked;

        public AgentWriteContext(string agentName, string objectType, string objectName, bool commented)
        {
            AgentName  = agentName ?? string.Empty;
            ObjectType = objectType ?? string.Empty;
            ObjectName = objectName ?? string.Empty;
            Commented  = commented;
        }

        public string AgentName  { get; }
        public string ObjectType { get; }
        public string ObjectName { get; }

        /// <summary>true = el agente propone código como comentario (front-matter commented: true, el valor por defecto).</summary>
        public bool Commented { get; }

        public bool IsRevoked => _revoked;

        public void Revoke() { _revoked = true; }

        public override string ToString() => $"{AgentName} → {ObjectType}:{ObjectName}";
    }
}
