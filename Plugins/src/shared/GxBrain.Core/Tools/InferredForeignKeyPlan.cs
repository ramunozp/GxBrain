using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Aplica sobre un FkModel (en memoria) las acciones de un plan que cambian la estructura de las
    /// Transactions o los subtipos. El resto de las acciones se ignora.
    /// </summary>
    public static class InferredForeignKeyPlan
    {
        // "Sub:Super", como texto o dentro de un arreglo JSON de textos.
        private static readonly Regex SubtypePair = new Regex(@"([\w]+)\s*:\s*([\w]+)", RegexOptions.Compiled);
        // Arreglo JSON de objetos {"name": ..., "supertype": ...}.
        private static readonly Regex SubtypeJson = new Regex(
            "\"(?:name|subtypeName)\"\\s*:\\s*\"(\\w+)\"\\s*,\\s*\"(?:supertype|superType|baseType)\"\\s*:\\s*\"(\\w+)\"",
            RegexOptions.Compiled);

        /// <summary>Aplica el plan sobre 'model' y devuelve las Transactions que el plan toca.</summary>
        public static HashSet<string> Apply(FkModel model, IEnumerable<ToolCallEntry> actions)
        {
            var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions ?? Enumerable.Empty<ToolCallEntry>())
                ApplyOne(model, a, touched);
            return touched;
        }

        /// <summary>true si alguna acción del plan cambia la estructura de una Transaction.</summary>
        public static bool ChangesStructure(IEnumerable<ToolCallEntry> actions)
            => Apply(new FkModel(), actions).Count > 0;

        private static void ApplyOne(FkModel model, ToolCallEntry action, HashSet<string> touched)
        {
            if (action == null) return;
            var tool = ToolNameNormalizer.Normalize(action.Tool) ?? "";
            switch (tool.ToLowerInvariant())
            {
                case "create_object":
                {
                    var key = ActionTarget.AutoKeyAttributeName(action);
                    if (key == null || IsTrue(Read(action, "temporary"))) return;
                    var trn = model.GetOrAdd(Read(action, "objectName"));
                    if (trn.Levels[0].Find(key) == null)
                        trn.Levels[0].Attributes.Add(new FkAttribute { Name = key, IsKey = true });
                    touched.Add(trn.Name);
                    return;
                }
                case "add_transaction_attribute":
                {
                    var name = Read(action, "objectName");
                    var attr = Read(action, "attributeName");
                    if (name == null || attr == null) return;
                    var level = model.GetOrAdd(name).LevelAt(ReadInt(action, "levelIndex"));
                    var key = Read(action, "isPrimaryKey") ?? Read(action, "isKey");
                    var existing = level.Find(attr);
                    if (existing == null)
                        level.Attributes.Add(new FkAttribute { Name = attr, IsKey = IsTrue(key) });
                    else if (key != null)
                        existing.IsKey = IsTrue(key);
                    touched.Add(name);
                    return;
                }
                case "add_transaction_level":
                {
                    var name = Read(action, "objectName");
                    var key = Read(action, "keyAttributeName");
                    if (name == null || key == null) return;
                    var level = new FkLevel { ParentIndex = ReadInt(action, "parentLevelIndex") };
                    level.Attributes.Add(new FkAttribute { Name = key, IsKey = true });
                    model.GetOrAdd(name).Levels.Add(level);
                    touched.Add(name);
                    return;
                }
                case "remove_transaction_attribute":
                {
                    var name = Read(action, "objectName");
                    var attr = Read(action, "attributeName");
                    if (name == null || attr == null || !model.Transactions.TryGetValue(name, out var trn)) return;
                    foreach (var level in trn.Levels)
                        level.Attributes.RemoveAll(x => string.Equals(x.Name, attr, StringComparison.OrdinalIgnoreCase));
                    touched.Add(name);
                    return;
                }
                case "create_subtype_group":
                {
                    var spec = Read(action, "subtypes") ?? "";
                    var matches = SubtypeJson.Matches(spec);
                    if (matches.Count == 0) matches = SubtypePair.Matches(spec);
                    foreach (Match m in matches) model.Subtypes[m.Groups[1].Value] = m.Groups[2].Value;
                    return;
                }
                case "add_subtype":
                {
                    var sub = Read(action, "subtypeName");
                    var super = Read(action, "supertype");
                    if (sub != null && super != null) model.Subtypes[sub.Trim()] = super.Trim();
                    return;
                }
                case "build_transaction":
                {
                    if (action.Parameters != null && action.Parameters.TryGetValue("actions", out var inner)
                        && inner is IEnumerable<ToolCallEntry> list)
                        foreach (var x in list) ApplyOne(model, x, touched);
                    return;
                }
            }
        }

        private static string Read(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static int ReadInt(ToolCallEntry action, string key)
            => int.TryParse(Read(action, key), out var n) && n >= 0 && n < 100 ? n : 0;

        private static bool IsTrue(string value)
            => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }
}
