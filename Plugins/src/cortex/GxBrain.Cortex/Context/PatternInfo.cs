using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Objeto generado por una instancia de patrón (índice del padre): nombre, tipo y rol.</summary>
    public sealed class PatternGeneratedItem
    {
        public string Name { get; }
        public string Type { get; }
        public string Role { get; }

        public PatternGeneratedItem(string name, string type, string role)
        {
            Name = name;
            Type = type;
            Role = role;
        }
    }

    /// <summary>
    /// Información de patrón del objeto en foco (solo se calcula para ese objeto, nunca en lote).
    /// Dos formas: objeto GENERADO por una instancia (<see cref="IsGenerated"/>, con rol) o PADRE con
    /// instancia (con la lista de objetos generados). Es un DTO puro: lo llena nexus, cortex solo lo formatea.
    /// </summary>
    public sealed class PatternInfo
    {
        public bool IsGenerated { get; }
        public string Pattern { get; }
        public string InstanceName { get; }
        public string Parent { get; }
        public string ParentType { get; }
        public string Role { get; }
        public string RoleSource { get; }
        public IReadOnlyList<PatternGeneratedItem> GeneratedObjects { get; }

        public PatternInfo(bool isGenerated, string pattern, string instanceName, string parent, string parentType,
            string role = null, string roleSource = null, IReadOnlyList<PatternGeneratedItem> generatedObjects = null)
        {
            IsGenerated = isGenerated;
            Pattern = pattern;
            InstanceName = instanceName;
            Parent = parent;
            ParentType = parentType;
            Role = role;
            RoleSource = roleSource;
            GeneratedObjects = generatedObjects ?? new List<PatternGeneratedItem>();
        }
    }
}
