using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Foto de la KB: sección → (clave → huella). Solo datos, sin SDK.</summary>
    public sealed class KbSnapshot
    {
        public SortedDictionary<string, SortedDictionary<string, string>> Sections { get; } =
            new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);

        /// <summary>Lo que no se pudo leer. Cada entrada es un FALLO: lo no comprobado no es "idéntico".</summary>
        public List<string> Failures { get; } = new List<string>();

        public SortedDictionary<string, string> Section(string name)
        {
            if (!Sections.TryGetValue(name, out var section))
                Sections[name] = section = new SortedDictionary<string, string>(StringComparer.Ordinal);
            return section;
        }

        public void Add(string section, string key, string value)
        {
            var entries = Section(section);
            var unique = key;
            for (int n = 2; entries.ContainsKey(unique); n++) unique = key + "#" + n;
            entries[unique] = value;
        }
    }
}
