using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Core.Tools
{
    /// <summary>Clave foránea que GeneXus dejará inferida (no almacenada) en un nivel de una Transaction.</summary>
    public sealed class InferredForeignKey
    {
        public string Transaction { get; set; }
        public int LevelIndex { get; set; }
        public string Attribute { get; set; }
        /// <summary>Camino por el que también se llega al atributo: "Fk → Transaction → Fk → Transaction".</summary>
        public string Via { get; set; }

        /// <summary>true si el camino pasa por un subtipo: la documentación no lo asegura, se avisa como posible.</summary>
        public bool ViaSubtype { get; set; }

        public string Key => Transaction + "|" + LevelIndex + "|" + Attribute;

        public string ToWarning()
            => $"{Attribute} en {Transaction}{(LevelIndex > 0 ? $" (nivel {LevelIndex})" : "")} {(ViaSubtype ? "puede quedar inferido" : "quedará inferido")} vía {Via}; " +
               "si debe guardarse usa un subtipo (o quita el atributo si sobra).";
    }

    /// <summary>
    /// Detecta claves foráneas que también se alcanzan a través de otra clave foránea de la misma tabla
    /// (relación universal: mismo nombre = mismo dato), por lo que GeneXus no las almacena.
    /// Cada nivel es una tabla identificada por su clave completa; las que comparten clave se unen
    /// (transacciones paralelas). Es una aproximación: no considera fórmulas, índices únicos, redundancias
    /// declaradas. De los subtipos solo sigue las claves foráneas formadas por ellos.
    /// </summary>
    public static class InferredForeignKeyDetector
    {
        private sealed class Table
        {
            public HashSet<string> Key;
            public string Owner;
            public readonly HashSet<string> Attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public static List<InferredForeignKey> Detect(FkModel model)
        {
            var tables = BuildTables(model, out var levelTables);
            var result = new List<InferredForeignKey>();
            foreach (var entry in levelTables)
            {
                var table = entry.Table;
                foreach (var attr in entry.Level.Attributes)
                {
                    if (table.Key.Contains(attr.Name) || !IsForeignKey(model, tables, table, attr.Name)) continue;
                    // Primero los caminos por nombres iguales; solo si no hay, los que pasan por un subtipo.
                    var via = FindPath(model, tables, table, attr.Name, false);
                    var viaSubtype = via == null;
                    if (viaSubtype) via = FindPath(model, tables, table, attr.Name, true);
                    if (via == null) continue;
                    result.Add(new InferredForeignKey
                    {
                        Transaction = entry.Transaction,
                        LevelIndex = entry.LevelIndex,
                        Attribute = attr.Name,
                        Via = via,
                        ViaSubtype = viaSubtype
                    });
                }
            }
            return result;
        }

        private static List<(string Transaction, int LevelIndex, FkLevel Level, Table Table)> Levels(
            FkModel model, Dictionary<string, Table> byKey)
        {
            var list = new List<(string, int, FkLevel, Table)>();
            foreach (var trn in model.Transactions.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
                for (int i = 0; i < trn.Levels.Count; i++)
                {
                    var key = KeyOf(trn, i);
                    // Un nivel sin clave propia no define una tabla.
                    if (!trn.Levels[i].Attributes.Any(a => a.IsKey)) continue;
                    var id = string.Join("|", key.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)).ToLowerInvariant();
                    if (!byKey.TryGetValue(id, out var table))
                        byKey[id] = table = new Table { Key = key, Owner = trn.Name };
                    table.Attributes.UnionWith(key);
                    table.Attributes.UnionWith(trn.Levels[i].Attributes.Select(a => a.Name));
                    list.Add((trn.Name, i, trn.Levels[i], table));
                }
            return list;
        }

        private static List<Table> BuildTables(FkModel model,
            out List<(string Transaction, int LevelIndex, FkLevel Level, Table Table)> levels)
        {
            var byKey = new Dictionary<string, Table>();
            levels = Levels(model, byKey);
            return byKey.Values.ToList();
        }

        // Clave completa de un nivel: las claves de sus niveles contenedores más la propia.
        private static HashSet<string> KeyOf(FkTransaction trn, int index)
        {
            var key = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<int>();
            while (seen.Add(index))
            {
                key.UnionWith(trn.Levels[index].Attributes.Where(a => a.IsKey).Select(a => a.Name));
                if (index == 0) break;
                var parent = trn.Levels[index].ParentIndex;
                index = parent >= 0 && parent < index ? parent : 0;
            }
            return key;
        }

        // Atributo que forma parte de la clave de otra tabla referenciada desde ésta, directamente o como subtipo.
        private static bool IsForeignKey(FkModel model, List<Table> tables, Table table, string attribute)
        {
            if (tables.Any(t => t != table && t.Key.Contains(attribute) && t.Key.IsSubsetOf(table.Attributes)))
                return true;
            var super = Supertypes(model, attribute).LastOrDefault();
            return super != null && tables.Any(t => t != table && t.Key.Count == 1 && t.Key.Contains(super));
        }

        // Camino más corto desde otra clave foránea de la tabla hasta una tabla que tiene el atributo.
        // Con useSubtypes, cada atributo de la clave referenciada puede estar presente como un subtipo suyo.
        private static string FindPath(FkModel model, List<Table> tables, Table origin, string attribute, bool useSubtypes)
        {
            var visited = new HashSet<Table> { origin };
            var queue = new Queue<(Table Table, string Path)>();
            // La primera clave foránea del camino no puede usar el propio atributo.
            foreach (var next in References(model, tables, origin, attribute, useSubtypes)
                         .Where(r => !r.Used.Contains(attribute, StringComparer.OrdinalIgnoreCase)))
                if (visited.Add(next.Table)) queue.Enqueue((next.Table, Step(next.Table, next.Used)));
            while (queue.Count > 0)
            {
                var (table, path) = queue.Dequeue();
                if (table.Attributes.Contains(attribute)) return path;
                foreach (var next in References(model, tables, table, attribute, useSubtypes))
                    if (visited.Add(next.Table)) queue.Enqueue((next.Table, path + " → " + Step(next.Table, next.Used)));
            }
            return null;
        }

        // Tablas referenciadas desde 'from', con los atributos de 'from' que forman cada referencia.
        private static IEnumerable<(Table Table, List<string> Used)> References(
            FkModel model, List<Table> tables, Table from, string attribute, bool useSubtypes)
        {
            foreach (var table in tables.Where(t => t != from).OrderBy(t => t.Owner, StringComparer.OrdinalIgnoreCase))
            {
                var used = new List<string>();
                foreach (var key in table.Key)
                {
                    if (from.Attributes.Contains(key)) { used.Add(key); continue; }
                    // Si el buscado es la propia clave sustituida, por aquí es otro rol (p. ej. origen/destino).
                    if (!useSubtypes || string.Equals(key, attribute, StringComparison.OrdinalIgnoreCase)) break;
                    var subtype = from.Attributes
                        .Where(a => !string.Equals(a, key, StringComparison.OrdinalIgnoreCase) && IsSubtypeOf(model, a, key))
                        .OrderBy(a => a, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                    if (subtype == null) break;
                    used.Add(subtype);
                }
                if (used.Count == table.Key.Count) yield return (table, used);
            }
        }

        private static bool IsSubtypeOf(FkModel model, string attribute, string supertype)
            => Supertypes(model, attribute).Contains(supertype, StringComparer.OrdinalIgnoreCase);

        // Cadena de supertipos de un atributo (subtipo de subtipo incluido), sin él mismo.
        private static IEnumerable<string> Supertypes(FkModel model, string attribute)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { attribute };
            while (model.Subtypes.TryGetValue(attribute, out var next) && seen.Add(next))
                yield return attribute = next;
        }

        private static string Step(Table table, List<string> used)
            => string.Join("+", used.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) + " → " + table.Owner;
    }

    /// <summary>Avisos de un plan: los de las Transactions que toca y los que el plan provoca en otras.</summary>
    public static class InferredForeignKeyReview
    {
        public static List<InferredForeignKey> Review(FkModel existing, IEnumerable<Models.ToolCallEntry> actions)
        {
            var merged = existing.Clone();
            var touched = InferredForeignKeyPlan.Apply(merged, actions);
            if (touched.Count == 0) return new List<InferredForeignKey>();
            var before = InferredForeignKeyDetector.Detect(existing)
                .ToDictionary(f => f.Key, f => f.Via, StringComparer.OrdinalIgnoreCase);
            return InferredForeignKeyDetector.Detect(merged)
                .Where(f => touched.Contains(f.Transaction) || !before.ContainsKey(f.Key))
                .Where(f => !(before.TryGetValue(f.Key, out var via) && via == f.Via && IsStoredToday(existing, f)))
                .ToList();
        }

        // La aproximación ya lo daba por inferido por ese mismo camino, pero la KB dice que se guarda:
        // el aviso sería falso.
        private static bool IsStoredToday(FkModel existing, InferredForeignKey f)
            => existing.Transactions.TryGetValue(f.Transaction, out var trn)
               && f.LevelIndex < trn.Levels.Count
               && trn.Levels[f.LevelIndex].Find(f.Attribute)?.IsInferred == false;
    }
}
