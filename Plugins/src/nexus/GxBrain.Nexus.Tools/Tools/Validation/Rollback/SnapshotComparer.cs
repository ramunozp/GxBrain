using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    public sealed class SnapshotDifference
    {
        public string Section { get; set; }
        public string Key { get; set; }
        /// <summary>agregado, quitado o cambiado.</summary>
        public string Kind { get; set; }
        public string Before { get; set; }
        public string After { get; set; }

        public string Id => Section + "|" + Key;
    }

    /// <summary>Compara dos fotos. Lógica pura.</summary>
    public static class SnapshotComparer
    {
        public static List<SnapshotDifference> Compare(KbSnapshot before, KbSnapshot after)
        {
            var result = new List<SnapshotDifference>();
            var empty = new SortedDictionary<string, string>();
            // Los registros propios cambian solos por definición.
            var names = before.Sections.Keys.Union(after.Sections.Keys).Where(n => n != KbFilesSnapshot.LogSection).OrderBy(n => n, StringComparer.Ordinal);
            foreach (var name in names)
            {
                var a = before.Sections.TryGetValue(name, out var x) ? x : empty;
                var b = after.Sections.TryGetValue(name, out var y) ? y : empty;
                foreach (var key in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
                {
                    bool hadBefore = a.TryGetValue(key, out var old);
                    bool hasAfter = b.TryGetValue(key, out var now);
                    if (hadBefore && hasAfter && string.Equals(old, now, StringComparison.Ordinal)) continue;
                    result.Add(new SnapshotDifference
                    {
                        Section = name,
                        Key = key,
                        Kind = !hadBefore ? "agregado" : !hasAfter ? "quitado" : "cambiado",
                        Before = old,
                        After = now
                    });
                }
            }
            return result;
        }

        /// <summary>Separa lo que ya cambiaba sin hacer nada (demostrado con dos fotos seguidas).</summary>
        public static List<SnapshotDifference> Exclude(List<SnapshotDifference> differences,
            ICollection<string> volatileIds, List<SnapshotDifference> excluded)
        {
            var rest = new List<SnapshotDifference>();
            foreach (var d in differences)
                (volatileIds.Contains(d.Id) ? excluded : rest).Add(d);
            return rest;
        }
    }
}
