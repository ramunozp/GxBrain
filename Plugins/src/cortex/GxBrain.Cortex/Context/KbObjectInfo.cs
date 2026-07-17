using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Metadatos de un objeto de la KB usados para armar el contexto (snapshot, inventario,
    /// relaciones, manifest). Es la entrada "pura" — la lee un IKbReader desde la KB real.
    /// </summary>
    public class KbObjectInfo
    {
        public string Name { get; }
        public string Type { get; }
        public string Module { get; }

        /// <summary>Nombres de objetos que este objeto referencia (salientes / 1er nivel).</summary>
        public IReadOnlyList<string> References { get; }

        public KbObjectInfo(string name, string type, string module, IReadOnlyList<string> references = null)
        {
            Name = name;
            Type = type;
            Module = module;
            References = references ?? new List<string>();
        }
    }
}
