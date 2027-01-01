using System;
using System.Collections.Generic;

namespace GxBrain.Core.Tools
{
    /// <summary>Atributo directo de un nivel de Transaction.</summary>
    public sealed class FkAttribute
    {
        public string Name { get; set; }
        public bool IsKey { get; set; }
        /// <summary>Lo que dice hoy la KB (true = no se guarda); null si no existe todavía o no se sabe.</summary>
        public bool? IsInferred { get; set; }
    }

    /// <summary>Nivel de una Transaction. El índice 0 es la raíz; ParentIndex es el nivel que lo contiene.</summary>
    public sealed class FkLevel
    {
        public int ParentIndex { get; set; }
        public List<FkAttribute> Attributes { get; } = new List<FkAttribute>();

        public FkAttribute Find(string name)
            => Attributes.Find(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Estructura mínima de una Transaction para analizar sus claves foráneas.</summary>
    public sealed class FkTransaction
    {
        public string Name { get; set; }
        public List<FkLevel> Levels { get; } = new List<FkLevel>();

        public FkLevel LevelAt(int index)
        {
            while (Levels.Count <= index) Levels.Add(new FkLevel());
            return Levels[index];
        }
    }

    /// <summary>Modelo de datos: transacciones por nombre y subtipos (subtipo → supertipo).</summary>
    public sealed class FkModel
    {
        public Dictionary<string, FkTransaction> Transactions { get; } =
            new Dictionary<string, FkTransaction>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Subtypes { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public FkTransaction GetOrAdd(string name)
        {
            if (!Transactions.TryGetValue(name, out var trn))
            {
                Transactions[name] = trn = new FkTransaction { Name = name };
                trn.LevelAt(0);
            }
            return trn;
        }

        public FkModel Clone()
        {
            var copy = new FkModel();
            foreach (var t in Transactions.Values)
            {
                var trn = new FkTransaction { Name = t.Name };
                foreach (var level in t.Levels)
                {
                    var l = new FkLevel { ParentIndex = level.ParentIndex };
                    foreach (var a in level.Attributes) l.Attributes.Add(new FkAttribute
                        { Name = a.Name, IsKey = a.IsKey, IsInferred = a.IsInferred });
                    trn.Levels.Add(l);
                }
                copy.Transactions[t.Name] = trn;
            }
            foreach (var s in Subtypes) copy.Subtypes[s.Key] = s.Value;
            return copy;
        }
    }
}
