using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Datos reales del objeto en foco que se entregan al LLM: identidad, estructura por niveles
    /// (Transaction/BC) y parts (Rules/Events/Variables/Source). Las referencias padre/hijo se
    /// agregan al formatear (provienen del <see cref="RelationGraph"/>).
    /// </summary>
    public sealed class FocusObjectContent
    {
        public string Name { get; }
        public string Type { get; }
        public string Module { get; }
        public IReadOnlyList<FocusLevel> Levels { get; }
        public IReadOnlyList<FocusPart> Parts { get; }

        public FocusObjectContent(string name, string type, string module,
            IReadOnlyList<FocusLevel> levels, IReadOnlyList<FocusPart> parts)
        {
            Name = name;
            Type = type;
            Module = module;
            Levels = levels ?? new List<FocusLevel>();
            Parts = parts ?? new List<FocusPart>();
        }
    }
}
