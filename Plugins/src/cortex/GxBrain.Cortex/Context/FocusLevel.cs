using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Un nivel de la estructura del objeto en foco (Transaction/BC): nombre, tabla y atributos.</summary>
    public sealed class FocusLevel
    {
        public string Name { get; }
        public string Table { get; }
        public IReadOnlyList<FocusAttribute> Attributes { get; }
        public IReadOnlyList<FocusIndex> Indexes { get; }

        public FocusLevel(string name, string table, IReadOnlyList<FocusAttribute> attributes,
            IReadOnlyList<FocusIndex> indexes = null)
        {
            Name = name;
            Table = table;
            Attributes = attributes ?? new List<FocusAttribute>();
            Indexes = indexes ?? new List<FocusIndex>();
        }
    }
}
