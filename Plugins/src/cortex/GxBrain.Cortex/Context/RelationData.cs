using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Forma serializable del grafo de relaciones: por objeto, sus hijos (referencias salientes)
    /// y sus padres (quién lo referencia). Se persiste como kb-relations.json.
    /// </summary>
    public class RelationData
    {
        public Dictionary<string, List<string>> Children { get; set; } = new Dictionary<string, List<string>>();
        public Dictionary<string, List<string>> Parents { get; set; } = new Dictionary<string, List<string>>();
    }
}
