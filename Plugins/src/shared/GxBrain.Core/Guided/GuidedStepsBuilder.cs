using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Guía paso a paso para que el usuario haga un plan a mano en GeneXus (solo lectura).
    /// Función pura: no toca la KB ni el SDK. El texto actual de cada código lo entrega el llamador.
    /// Cada acción del plan aparece en la guía: lo que no reconoce se muestra con sus parámetros.
    /// </summary>
    public static class GuidedStepsBuilder
    {
        /// <summary>Devuelve la guía en markdown, un bloque por objeto, en el orden en que hay que hacerlo.</summary>
        /// <param name="actions">Acciones del plan.</param>
        /// <param name="language">es, en o pt.</param>
        /// <param name="currentText">Texto actual de un código que la acción modifica; null o vacío si no existe.</param>
        /// <param name="phaseLine">Línea de fase (en qué fase va y cuántos objetos hay en ella), o null si no hay fases.</param>
        public static string Build(IList<ToolCallEntry> actions, string language, Func<ToolCallEntry, string> currentText = null, string phaseLine = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("## " + GuidedTexts.Title(language));
            sb.AppendLine();
            sb.AppendLine(GuidedTexts.ReviewNote(language));
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(phaseLine))
            {
                sb.AppendLine(phaseLine);
                sb.AppendLine();
            }

            // Dependencias circulares (X llama a P y P usa X): el código que cierra el ciclo se deja para el final.
            var cycles = GuidedCycles.Find(actions);
            var deferred = new HashSet<ToolCallEntry>(cycles.Select(c => c.Action));
            var mainActions = (actions ?? new List<ToolCallEntry>()).Where(a => a != null && !deferred.Contains(a)).ToList();

            var sections = GuidedSectionPlanner.Plan(mainActions);
            if (sections.Count == 0 && cycles.Count == 0)
            {
                sb.AppendLine(GuidedTexts.NoSteps(language));
                return sb.ToString();
            }

            int n = 0;
            foreach (var section in sections)
            {
                n++;
                sb.AppendLine("### " + n + ". " + SectionTitle(language, section));
                sb.AppendLine();
                RenderSection(sb, section, language, currentText);
            }

            if (cycles.Count > 0)
            {
                n++;
                sb.AppendLine("### " + n + ". " + GuidedTexts.CycleTitle(language));
                sb.AppendLine();
                foreach (var c in cycles)
                    sb.AppendLine(GuidedTexts.CycleReason(language, c.Owner, c.Callee));
                sb.AppendLine();
                foreach (var section in GuidedSectionPlanner.Plan(cycles.Select(c => c.Action).ToList()))
                {
                    RenderSection(sb, section, language, currentText);
                }
            }
            return sb.ToString();
        }

        // Acciones de una sección, separadas por clase de paso. Cada acción cae en exactamente un grupo.
        private sealed class Buckets
        {
            public readonly List<ToolCallEntry> Creates = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Levels = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Attributes = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Indexes = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Variables = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> SdtItems = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Subtypes = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Properties = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Code = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Forms = new List<ToolCallEntry>();
            public readonly List<ToolCallEntry> Raw = new List<ToolCallEntry>();
        }

        private static Buckets Bucket(IEnumerable<ToolCallEntry> actions)
        {
            var b = new Buckets();
            foreach (var a in actions)
            {
                var tool = (ToolNameNormalizer.Normalize(a.Tool) ?? "").ToLowerInvariant();
                switch (tool)
                {
                    case "create_object": b.Creates.Add(a); break;
                    case "create_subtype_group": b.Creates.Add(a); b.Subtypes.Add(a); break;
                    case "add_transaction_level": b.Levels.Add(a); break;
                    case "add_transaction_attribute": b.Attributes.Add(a); break;
                    case "table_manage_index": b.Indexes.Add(a); break;
                    case "add_variable":
                    case "add_sdt_variable": b.Variables.Add(a); break;
                    case "add_sdt_item": b.SdtItems.Add(a); break;
                    case "update_object_property": b.Properties.Add(a); break;
                    case "set_part_content":
                    case "add_rule":
                    case "add_event": b.Code.Add(a); break;
                    case "set_webform_content": b.Forms.Add(a); break;
                    default: b.Raw.Add(a); break;
                }
            }
            return b;
        }

        // ── Encabezado de sección ────────────────────────────────────────────

        private static string SectionTitle(string lang, GuidedSection s)
        {
            if (s.Name == null) return GuidedTexts.CategoryOtherActions(lang);
            if (s.Rank == 8) return GuidedTexts.ObjectHeader(lang, GuidedTexts.CategoryExistingAttribute(lang), s.Name);
            return GuidedTexts.ObjectHeader(lang, CategoryOf(lang, s.Type), s.Name);
        }

        private static string CategoryOf(string lang, string type)
        {
            switch ((type ?? "").ToLowerInvariant())
            {
                case "module": return GuidedTexts.CategoryModule(lang);
                case "domain": return GuidedTexts.CategoryDomain(lang);
                case "transaction": return GuidedTexts.CategoryTransaction(lang);
                case "group": return GuidedTexts.CategoryGroup(lang);
                case "procedure": return GuidedTexts.CategoryProcedure(lang);
                case "webpanel":
                case "panel":
                case "webform": return GuidedTexts.CategoryScreen(lang);
                default: return GuidedTexts.CategoryOther(lang);
            }
        }

        // ── Cuerpo de sección ────────────────────────────────────────────────

        private static void RenderSection(StringBuilder sb, GuidedSection s, string lang, Func<ToolCallEntry, string> currentText)
        {
            var b = Bucket(s.Actions);
            foreach (var a in b.Creates) RenderCreate(sb, a, lang);
            RenderLevelsAndAttributes(sb, b, lang);
            RenderIndexes(sb, b.Indexes, lang);
            RenderVariables(sb, b.Variables, lang);
            RenderSdtItems(sb, b.SdtItems, lang);
            RenderSubtypes(sb, b.Subtypes, lang);
            RenderProperties(sb, b.Properties, lang);
            foreach (var a in b.Code) RenderCode(sb, a, lang, currentText);
            foreach (var a in b.Forms) RenderForm(sb, a, lang);
            foreach (var a in b.Raw) RenderRaw(sb, a, lang);
            sb.AppendLine();
        }

        private static void RenderCreate(StringBuilder sb, ToolCallEntry a, string lang)
        {
            var isGroup = string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_subtype_group", StringComparison.OrdinalIgnoreCase);
            var type = isGroup ? "SubType Group" : (ActionTarget.SdkTypeName(GuidedParams.Str(a, "objectType") ?? "") is string t && t.Length > 0 ? t : "—");
            var name = ActionTarget.NameOf(a) ?? "—";
            var module = GuidedParams.Str(a, "module");
            var isModule = string.Equals(type, "Module", StringComparison.OrdinalIgnoreCase);

            sb.AppendLine("- " + GuidedTexts.CreateBullet(lang, type, name));
            sb.AppendLine("  - " + (isModule || module == null ? GuidedTexts.WhereInKb(lang) : GuidedTexts.WhereInModule(lang, module)));
            var desc = GuidedParams.Str(a, "description");
            if (desc != null) sb.AppendLine("  - " + GuidedTexts.FieldDescription(lang) + ": " + desc);
            if (module != null && !isModule) sb.AppendLine("  - " + GuidedTexts.FieldModule(lang) + ": `" + module + "`");
            var dataType = TypeOfDomain(a);
            if (dataType != null) sb.AppendLine("  - " + GuidedTexts.FieldDataType(lang) + ": `" + dataType + "`");
            sb.AppendLine();

            var values = EnumValuesOf(a);
            if (values.Count > 0)
            {
                sb.Append(GuidedMarkdown.Table(
                    new[] { GuidedTexts.FieldName(lang), GuidedTexts.ColValue(lang), GuidedTexts.FieldDescription(lang) },
                    values));
                sb.AppendLine();
            }
        }

        private static string TypeOfDomain(ToolCallEntry a)
            => GuidedParams.TypeText(GuidedParams.Str(a, "dataType"), GuidedParams.Str(a, "length"), GuidedParams.Str(a, "decimals"));

        // Valores de un dominio: enumValues (name, value, description).
        private static List<IList<string>> EnumValuesOf(ToolCallEntry a)
        {
            var rows = new List<IList<string>>();
            if (a?.Parameters == null || !a.Parameters.TryGetValue("enumValues", out var raw) || raw == null) return rows;
            if (!(JToken.FromObject(raw) is JArray arr)) return rows;
            foreach (var item in arr.OfType<JObject>())
                rows.Add(new List<string>
                {
                    item.Value<string>("name") ?? "",
                    item.Value<string>("value") ?? "",
                    item.Value<string>("description") ?? ""
                });
            return rows;
        }

        // Niveles y atributos de una transacción. Un levelIndex k refiere al k-ésimo nivel creado (1 es el primero).
        private static void RenderLevelsAndAttributes(StringBuilder sb, Buckets b, string lang)
        {
            var levelNames = b.Levels.Select((lv, i) => GuidedParams.Str(lv, "levelName") ?? ("Nivel " + (i + 1))).ToList();

            if (b.Levels.Count > 0)
            {
                var rows = b.Levels.Select((lv, i) => (IList<string>)new List<string>
                {
                    (i + 1).ToString(),
                    levelNames[i],
                    GuidedParams.Str(lv, "keyAttributeName") ?? "",
                    GuidedParams.TypeText(GuidedParams.Str(lv, "dataType"), GuidedParams.Str(lv, "length"), GuidedParams.Str(lv, "decimals")) ?? "",
                    LevelLabel(lang, GuidedParams.Int(lv, "parentLevelIndex") ?? 0, levelNames)
                }).ToList();
                sb.Append(GuidedMarkdown.Table(
                    new[] { GuidedTexts.ColLevelNumber(lang), GuidedTexts.ColLevelName(lang), GuidedTexts.ColKey(lang), GuidedTexts.ColType(lang), GuidedTexts.ColParent(lang) },
                    rows));
                sb.AppendLine();
            }

            if (b.Attributes.Count == 0) return;
            bool anyReference = false;
            var attrRows = new List<IList<string>>();
            foreach (var a in b.Attributes)
            {
                var dataType = GuidedParams.Str(a, "dataType");
                var basedOn = GuidedParams.Str(a, "basedOnDomain");
                string typeCell;
                if (dataType != null) typeCell = TypeOfDomain(a);
                else if (basedOn == null) { typeCell = GuidedTexts.ReferenceNotCreated(lang); anyReference = true; }
                else typeCell = "";

                var key = new List<string>();
                if (GuidedParams.IsTrue(a, "isPrimaryKey")) key.Add(GuidedTexts.Yes(lang));
                if (GuidedParams.IsTrue(a, "autonumber")) key.Add(GuidedTexts.Autonumber(lang));

                var nullable = GuidedParams.Bool(a, "isNullable");
                attrRows.Add(new List<string>
                {
                    GuidedParams.Str(a, "attributeName") ?? "",
                    LevelOfAttribute(lang, a, levelNames),
                    typeCell,
                    string.Join(", ", key),
                    nullable == null ? "" : (nullable.Value ? GuidedTexts.Yes(lang) : GuidedTexts.No(lang)),
                    basedOn ?? "",
                    GuidedParams.Str(a, "columnTitle") ?? "",
                    GuidedParams.Str(a, "description") ?? ""
                });
            }
            sb.Append(GuidedMarkdown.Table(
                new[] { GuidedTexts.ColAttribute(lang), GuidedTexts.ColLevel(lang), GuidedTexts.ColType(lang), GuidedTexts.ColKey(lang),
                        GuidedTexts.ColNullable(lang), GuidedTexts.ColBasedOn(lang), GuidedTexts.ColTitle(lang), GuidedTexts.ColDescription(lang) },
                attrRows));
            sb.AppendLine();
            if (attrRows.Any(r => !string.IsNullOrEmpty(r[6]))) sb.AppendLine(GuidedTexts.TitleNote(lang));
            if (anyReference) sb.AppendLine(GuidedTexts.ReferenceNote(lang));
            sb.AppendLine();
        }

        private static string LevelLabel(string lang, int level, IList<string> levelNames)
        {
            if (level == 0) return GuidedTexts.BaseLevel(lang);
            return level >= 1 && level <= levelNames.Count ? levelNames[level - 1] : level.ToString();
        }

        private static string LevelOfAttribute(string lang, ToolCallEntry a, IList<string> levelNames)
        {
            var level = GuidedParams.Int(a, "levelIndex");
            return level == null ? GuidedTexts.BaseLevel(lang) : LevelLabel(lang, level.Value, levelNames);
        }

        private static void RenderIndexes(StringBuilder sb, List<ToolCallEntry> indexes, string lang)
        {
            if (indexes.Count == 0) return;
            var rows = indexes.Select(a =>
            {
                var action = GuidedParams.Str(a, "action");
                var name = GuidedParams.Str(a, "indexName") ?? "";
                if (action != null && !string.Equals(action, "create", StringComparison.OrdinalIgnoreCase)) name += " (" + action + ")";
                return (IList<string>)new List<string>
                {
                    name,
                    GuidedParams.Str(a, "columns") ?? "",
                    GuidedParams.IsTrue(a, "isUnique") ? GuidedTexts.Yes(lang) : GuidedTexts.No(lang)
                };
            }).ToList();
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColIndex(lang), GuidedTexts.ColColumns(lang), GuidedTexts.ColUnique(lang) }, rows));
            sb.AppendLine();
        }

        private static void RenderVariables(StringBuilder sb, List<ToolCallEntry> variables, string lang)
        {
            if (variables.Count == 0) return;
            var rows = variables.Select(a =>
            {
                string typeCell;
                if (GuidedParams.Str(a, "sdtName") != null)
                    typeCell = GuidedTexts.SdtVariable(lang, GuidedParams.Str(a, "sdtName"), GuidedParams.Str(a, "sdtModule") ?? "",
                        GuidedParams.IsTrue(a, "isCollection"));
                else if (GuidedParams.Str(a, "basedOnAttribute") is string attr) typeCell = GuidedTexts.BasedOnAttribute(lang, attr);
                else typeCell = TypeOfDomain(a) ?? "";
                return (IList<string>)new List<string>
                {
                    GuidedParams.Str(a, "variableName") ?? "",
                    typeCell,
                    GuidedParams.Str(a, "description") ?? ""
                };
            }).ToList();
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColVariable(lang), GuidedTexts.ColVarType(lang), GuidedTexts.ColDescription(lang) }, rows));
            sb.AppendLine();
        }

        private static void RenderSdtItems(StringBuilder sb, List<ToolCallEntry> items, string lang)
        {
            if (items.Count == 0) return;
            var rows = items.Select(a => (IList<string>)new List<string>
            {
                GuidedParams.Str(a, "itemName") ?? "",
                TypeOfDomain(a) ?? "",
                GuidedParams.Str(a, "description") ?? ""
            }).ToList();
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColItem(lang), GuidedTexts.ColType(lang), GuidedTexts.ColDescription(lang) }, rows));
            sb.AppendLine();
        }

        // Subtipos: "Subtipo:Supertipo, ...". Sin dos puntos, el supertipo queda sin indicar.
        private static void RenderSubtypes(StringBuilder sb, List<ToolCallEntry> groups, string lang)
        {
            var rows = new List<IList<string>>();
            foreach (var g in groups)
                foreach (var spec in (GuidedParams.Str(g, "subtypes") ?? "").Split(','))
                {
                    var colon = spec.IndexOf(':');
                    var sub = (colon > 0 ? spec.Substring(0, colon) : spec).Trim();
                    if (sub.Length == 0) continue;
                    var super = colon > 0 ? spec.Substring(colon + 1).Trim() : "";
                    rows.Add(new List<string> { sub, super });
                }
            if (rows.Count == 0) return;
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColSubtype(lang), GuidedTexts.ColSupertype(lang) }, rows));
            sb.AppendLine();
        }

        private static void RenderProperties(StringBuilder sb, List<ToolCallEntry> props, string lang)
        {
            if (props.Count == 0) return;
            var rows = props.Select(a =>
            {
                var isAttribute = string.Equals(ActionTarget.SdkTypeName(GuidedParams.Str(a, "objectType") ?? ""), ActionTarget.AttributeType,
                    StringComparison.OrdinalIgnoreCase);
                return (IList<string>)new List<string>
                {
                    isAttribute ? (GuidedParams.Str(a, "objectName") ?? "") : "—",
                    GuidedPropertyNames.Display(GuidedParams.Str(a, "propertyName") ?? ""),
                    GuidedParams.Str(a, "propertyValue") ?? ""
                };
            }).ToList();
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColAttribute(lang), GuidedTexts.ColProperty(lang), GuidedTexts.ColValue(lang) }, rows));
            sb.AppendLine();
        }

        // Código: sección donde se pega, y el bloque completo. Con texto previo, bloque «Antes» y bloque «Después».
        private static void RenderCode(StringBuilder sb, ToolCallEntry a, string lang, Func<ToolCallEntry, string> currentText)
        {
            var tool = (ToolNameNormalizer.Normalize(a.Tool) ?? "").ToLowerInvariant();
            string label, body;
            if (tool == "add_event")
            {
                var evt = GuidedParams.Str(a, "eventName") ?? "";
                label = GuidedTexts.EventLabel(lang, evt);
                body = EventBlock(evt, GuidedParams.Str(a, "eventCode") ?? "");
            }
            else if (tool == "add_rule")
            {
                label = GuidedTexts.RuleLabel(lang);
                body = GuidedParams.Str(a, "rule") ?? "";
            }
            else
            {
                label = GuidedTexts.CodeIn(lang, SectionName(GuidedParams.Str(a, "partName")));
                body = GuidedParams.Str(a, "content") ?? "";
            }

            sb.AppendLine(label);
            sb.AppendLine();
            var before = currentText?.Invoke(a);
            if (!string.IsNullOrWhiteSpace(before))
            {
                sb.AppendLine(GuidedTexts.CodeBefore(lang));
                sb.AppendLine();
                sb.Append(GuidedMarkdown.Code(before));
                sb.AppendLine();
                sb.AppendLine(GuidedTexts.CodeAfter(lang));
                sb.AppendLine();
            }
            sb.Append(GuidedMarkdown.Code(body));
            sb.AppendLine();
        }

        // Nombre de la sección de GeneXus para una parte de código.
        private static string SectionName(string part)
        {
            switch (part ?? "")
            {
                case "RulesPart": return "Rules";
                case "EventsPart": return "Events";
                case "SourcePart": return "Source";
                default: return part ?? "";
            }
        }

        // Bloque de evento con el formato de la parte Events: Event 'Nombre' ... EndEvent.
        private static string EventBlock(string name, string code)
            => "Event '" + name + "'\n\t" + code.Trim('\r', '\n').Replace("\n", "\n\t") + "\nEndEvent";

        // Formulario: se listan los controles, no se pega el XML.
        private static void RenderForm(StringBuilder sb, ToolCallEntry a, string lang)
        {
            sb.AppendLine(GuidedTexts.FormLabel(lang));
            sb.AppendLine();
            var controls = GuidedFormControls.Parse(GuidedParams.Str(a, "content"));
            if (controls.Count == 0)
            {
                sb.AppendLine(GuidedTexts.FormNoControls(lang));
                sb.AppendLine();
                return;
            }
            var rows = controls.Select(c => (IList<string>)new List<string>
            {
                // El control «data» es un campo de datos: se muestra con su nombre en el idioma de la guía.
                string.Equals(c.Control, "data", StringComparison.OrdinalIgnoreCase) ? GuidedTexts.ControlField(lang) : (c.Control ?? c.Tag),
                c.Variable ?? "—",
                c.Label ?? "—"
            }).ToList();
            sb.Append(GuidedMarkdown.Table(new[] { GuidedTexts.ColControl(lang), GuidedTexts.ColVariable(lang), GuidedTexts.ColLabel(lang) }, rows));
            sb.AppendLine();
        }

        // Acción que la guía no sabe explicar: se muestra con todos sus parámetros.
        private static void RenderRaw(StringBuilder sb, ToolCallEntry a, string lang)
        {
            sb.AppendLine(GuidedTexts.UnknownAction(lang, a.Tool ?? ""));
            sb.AppendLine();
            sb.Append(GuidedMarkdown.Code(JsonConvert.SerializeObject(a.Parameters ?? new Dictionary<string, object>(), Newtonsoft.Json.Formatting.Indented), "json"));
            sb.AppendLine();
        }
    }
}
