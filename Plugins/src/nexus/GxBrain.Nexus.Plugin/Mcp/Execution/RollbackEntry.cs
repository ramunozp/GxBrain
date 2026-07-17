using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>Operación inversa a aplicar para deshacer una action ya ejecutada.</summary>
    public class RollbackEntry
    {
        public string Tool { get; set; }
        public Dictionary<string, object> Parameters { get; set; }
        public string Description { get; set; }
    }
}
