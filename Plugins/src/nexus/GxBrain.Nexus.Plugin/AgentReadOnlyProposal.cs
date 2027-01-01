using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Parte pura de la propuesta que un agente autónomo deja pendiente con solo lectura: une lo que
    /// propuso en vivo (batch) con sus acciones finales, sin repetir la misma acción.
    /// </summary>
    public static class AgentReadOnlyProposal
    {
        public static List<ToolCallEntry> Merge(IEnumerable<ToolCallEntry> live, IEnumerable<ToolCallEntry> finals)
        {
            var seen = new HashSet<string>();
            return (live ?? Enumerable.Empty<ToolCallEntry>())
                .Concat(finals ?? Enumerable.Empty<ToolCallEntry>())
                .Where(a => a != null && seen.Add(AgentFlushResult.ActionKey(a)))
                .ToList();
        }
    }
}
