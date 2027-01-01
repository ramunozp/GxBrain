using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Tope de tiempo para leer las Transactions de la KB: el aviso no debe demorar la validación.
        private const int InferredFkReadBudgetMs = 8000;
        private const int InferredFkMaxWarnings = 20;

        /// <summary>
        /// Aviso (no bloqueante) de claves foráneas del plan que GeneXus dejará inferidas; "" si no hay.
        /// </summary>
        private string InferredForeignKeyNote(List<ToolCallEntry> actions)
        {
            try
            {
                if (_toolsWrapper == null || !InferredForeignKeyPlan.ChangesStructure(actions)) return "";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var model = ReadFkModel(sw, out var partial);
                var findings = InferredForeignKeyReview.Review(model, actions);
                Log.Info($"[GxBrain/Perf] InferredForeignKeyNote → {sw.ElapsedMilliseconds}ms (avisos={findings.Count}, parcial={partial})");
                if (findings.Count == 0) return "";

                var note = new StringBuilder();
                note.AppendLine("AVISO — claves foráneas que quedarán INFERIDAS (no se guardan):");
                foreach (var f in findings.Take(InferredFkMaxWarnings)) note.AppendLine("- " + f.ToWarning());
                if (findings.Count > InferredFkMaxWarnings)
                    note.AppendLine($"- ... y {findings.Count - InferredFkMaxWarnings} más.");
                if (partial)
                    note.AppendLine("(Revisión parcial: no se alcanzó a leer todas las Transactions de la KB.)");
                return note.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] InferredForeignKeyNote: " + ex.Message);
                return "";
            }
        }

        private JObject InvokeForJson(string tool, Dictionary<string, object> parameters)
        {
            var result = _toolsWrapper.Invoke(tool, parameters, _session);
            return result?.Success == true && result.Data != null ? JObject.FromObject(result.Data) : null;
        }

        // Estructura de las Transactions de la KB y sus subtipos, leída con las tools de lectura.
        private FkModel ReadFkModel(System.Diagnostics.Stopwatch sw, out bool partial)
        {
            partial = false;
            var model = new FkModel();

            var groups = InvokeForJson("get_subtype_group", new Dictionary<string, object>())?["groups"] as JArray;
            foreach (var group in groups ?? new JArray())
            {
                if (sw.ElapsedMilliseconds > InferredFkReadBudgetMs) { partial = true; return model; }
                var data = InvokeForJson("get_subtype_group",
                    new Dictionary<string, object> { { "groupName", group.ToString() } });
                foreach (var s in data?["subtypes"] as JArray ?? new JArray())
                    if ((string)s["name"] is string sub && (string)s["supertype"] is string super)
                        model.Subtypes[sub] = super;
            }

            var list = InvokeForJson("list_objects_by_type", new Dictionary<string, object>
            {
                { "objectType", "Transaction" }, { "maxResults", 5000 }
            });
            foreach (var item in list?["objects"] as JArray ?? new JArray())
            {
                var name = (string)item["name"];
                if (string.IsNullOrEmpty(name)) continue;
                int levels = 1;
                for (int i = 0; i < levels; i++)
                {
                    if (sw.ElapsedMilliseconds > InferredFkReadBudgetMs) { partial = true; return model; }
                    var data = InvokeForJson("get_transaction_attributes", new Dictionary<string, object>
                    {
                        { "objectName", name }, { "objectType", "Transaction" },
                        { "levelIndex", i }, { "fromStructure", true }
                    });
                    if (data == null) break;
                    levels = (int?)data["totalLevels"] ?? 1;
                    var level = model.GetOrAdd(name).LevelAt(i);
                    foreach (var a in data["attributes"] as JArray ?? new JArray())
                        level.Attributes.Add(new FkAttribute
                        {
                            Name = (string)a["name"],
                            IsKey = (bool?)a["isPrimaryKey"] == true,
                            IsInferred = (bool?)a["isInferred"]
                        });
                }
            }
            return model;
        }
    }
}
