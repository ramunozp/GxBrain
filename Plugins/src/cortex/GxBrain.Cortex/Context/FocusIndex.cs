using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Un índice de la tabla del objeto en foco: nombre, tipo y atributos que lo componen.</summary>
    public sealed class FocusIndex
    {
        public string Name { get; }
        public string Type { get; }
        public IReadOnlyList<string> Members { get; }

        public FocusIndex(string name, string type, IReadOnlyList<string> members)
        {
            Name = name;
            Type = type;
            Members = members ?? new List<string>();
        }
    }
}
