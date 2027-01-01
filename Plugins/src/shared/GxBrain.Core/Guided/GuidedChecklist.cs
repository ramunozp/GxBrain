using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Comprobaciones que se pueden hacer leyendo la KB, derivadas del plan. Función pura: no lee la KB.
    /// La lectura la hace otra tarea, que compara cada <see cref="GuidedCheck"/> con lo que encuentra.
    /// Toda acción tiene al menos una comprobación: la que no se puede leer es «no lo puedo comprobar: confírmalo tú» (kind unverifiable).
    /// </summary>
    public static class GuidedChecklist
    {
        /// <summary>Lista de comprobaciones del plan, en el orden de las acciones, con texto en el idioma pedido.</summary>
        public static IList<GuidedCheck> Build(IList<ToolCallEntry> actions, string language)
        {
            var result = new List<GuidedCheck>();
            var list = actions?.Where(a => a != null).ToList() ?? new List<ToolCallEntry>();
            // Ordinal de cada nivel nuevo por transacción: levelIndex k = k-ésimo nivel creado (1 es el primero), como en GuidedStepsBuilder.
            var levelsSeen = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var a in list)
            {
                int ordinal = 0;
                if (string.Equals(ToolNameNormalizer.Normalize(a.Tool), "add_transaction_level", System.StringComparison.OrdinalIgnoreCase))
                {
                    var owner = ActionTarget.NameOf(a) ?? string.Empty;
                    levelsSeen.TryGetValue(owner, out var seen);
                    ordinal = seen + 1;
                    levelsSeen[owner] = ordinal;
                }
                result.AddRange(ChecksOf(a, language, ordinal));
            }
            return result;
        }

        // Una acción puede dar varias comprobaciones. Ninguna acción queda sin comprobación: lo que no se lee es «no lo puedo comprobar».
        private static IEnumerable<GuidedCheck> ChecksOf(ToolCallEntry a, string lang, int levelOrdinal)
        {
            var tool = ToolNameNormalizer.Normalize(a.Tool) ?? "";
            var name = ActionTarget.NameOf(a);

            if (string.Equals(tool, "rename_object", System.StringComparison.OrdinalIgnoreCase))
            {
                // El nombre nuevo existe y el viejo ya no.
                var type = ActionTarget.SdkTypeName(GuidedParams.Str(a, "objectType") ?? "");
                var newName = GuidedParams.Str(a, "newObjectName") ?? GuidedParams.Str(a, "newName");
                if (!string.IsNullOrWhiteSpace(newName))
                    yield return new GuidedCheck
                    {
                        Kind = "object_exists", ObjectType = type, ObjectName = newName, Expected = type,
                        UserText = GuidedTexts.CheckObjectExists(lang, type, newName)
                    };
                if (!string.IsNullOrWhiteSpace(name))
                    yield return new GuidedCheck
                    {
                        Kind = "object_absent", ObjectType = type, ObjectName = name,
                        UserText = GuidedTexts.CheckObjectAbsent(lang, type, name)
                    };
                if (string.IsNullOrWhiteSpace(newName) && string.IsNullOrWhiteSpace(name))
                    yield return Unverifiable(a, lang);
                yield break;
            }

            if (string.Equals(tool, "update_variable", System.StringComparison.OrdinalIgnoreCase))
            {
                var type = ActionTarget.SdkTypeName(GuidedParams.Str(a, "objectType") ?? "");
                var varName = GuidedParams.Str(a, "variableName");
                var dataType = GuidedParams.Str(a, "dataType");
                var description = GuidedParams.Str(a, "description");
                var length = GuidedParams.Int(a, "length");
                if (dataType != null)
                    yield return new GuidedCheck
                    {
                        Kind = "variable_exists", ObjectType = type, ObjectName = name, Target = varName,
                        ExpectedType = dataType, ExpectedLength = length is int len && len > 0 ? len : (int?)null,
                        UserText = GuidedTexts.CheckVariableType(lang, varName, name)
                    };
                if (description != null)
                    yield return new GuidedCheck
                    {
                        Kind = "variable_description", ObjectType = type, ObjectName = name, Target = varName,
                        Expected = description, UserText = GuidedTexts.CheckVariableDescription(lang, varName, name)
                    };
                if (dataType == null && description == null)
                    yield return Unverifiable(a, lang);
                yield break;
            }

            if (string.Equals(tool, "add_transaction_level", System.StringComparison.OrdinalIgnoreCase))
            {
                yield return CheckOf(a, lang);
                // La clave del nivel: el atributo clave está en ese nivel (levelIndex = ordinal del nivel en el plan).
                var key = GuidedParams.Str(a, "keyAttributeName");
                if (key != null)
                {
                    var keyLength = GuidedParams.Int(a, "length");
                    yield return new GuidedCheck
                    {
                        Kind = "attribute_in_transaction", ObjectType = "Transaction", ObjectName = name,
                        Target = key, Detail = levelOrdinal.ToString(),
                        ExpectedType = GuidedParams.Str(a, "dataType"),
                        ExpectedLength = keyLength is int kl && kl > 0 ? kl : (int?)null,
                        UserText = GuidedTexts.CheckAttributeInTransaction(lang, key, name, levelOrdinal.ToString())
                    };
                }
                yield break;
            }

            var single = CheckOf(a, lang);
            if (single != null) yield return single;
            if (string.Equals(tool, "create_subtype_group", System.StringComparison.OrdinalIgnoreCase))
                foreach (var sub in SubtypeChecks(a, lang)) yield return sub;
        }

        private static GuidedCheck Unverifiable(ToolCallEntry a, string lang)
        {
            var name = ActionTarget.NameOf(a);
            return new GuidedCheck
            {
                Kind = "unverifiable", ObjectName = name,
                UserText = GuidedTexts.CheckUnverifiable(lang, a.Tool ?? "", name)
            };
        }

        private static GuidedCheck CheckOf(ToolCallEntry a, string lang)
        {
            var tool = (ToolNameNormalizer.Normalize(a.Tool) ?? "").ToLowerInvariant();
            var name = ActionTarget.NameOf(a);
            var type = ActionTarget.SdkTypeName(GuidedParams.Str(a, "objectType") ?? "");
            switch (tool)
            {
                case "delete_object":
                    return new GuidedCheck
                    {
                        Kind = "object_absent", ObjectType = type, ObjectName = name,
                        UserText = GuidedTexts.CheckObjectAbsent(lang, type, name)
                    };
                case "move_object_to_folder":
                    return new GuidedCheck
                    {
                        Kind = "object_in_folder", ObjectType = type, ObjectName = name, Expected = GuidedParams.Str(a, "targetFolder"),
                        UserText = GuidedTexts.CheckObjectInFolder(lang, name, GuidedParams.Str(a, "targetFolder"))
                    };
                case "add_sdt_item":
                    return new GuidedCheck
                    {
                        Kind = "sdt_item_exists", ObjectType = "SDT", ObjectName = name, Target = GuidedParams.Str(a, "itemName"),
                        ExpectedType = GuidedParams.Str(a, "dataType"), Expected = GuidedParams.Str(a, "basedOnDomain"),
                        UserText = GuidedTexts.CheckSdtItem(lang, GuidedParams.Str(a, "itemName"), name)
                    };
                case "add_sdt_level":
                    return new GuidedCheck
                    {
                        Kind = "sdt_level_exists", ObjectType = "SDT", ObjectName = name, Target = GuidedParams.Str(a, "levelName"),
                        Detail = GuidedParams.Str(a, "parentLevelName"),
                        UserText = GuidedTexts.CheckSdtLevel(lang, GuidedParams.Str(a, "levelName"), name)
                    };
                case "add_subtype":
                    return new GuidedCheck
                    {
                        Kind = "subtype_in_group", ObjectType = "Group", ObjectName = GuidedParams.Str(a, "groupName"),
                        Target = GuidedParams.Str(a, "subtypeName"), Expected = GuidedParams.Str(a, "supertype"),
                        UserText = GuidedTexts.CheckSubtypeInGroup(lang, GuidedParams.Str(a, "subtypeName"),
                            GuidedParams.Str(a, "supertype"), GuidedParams.Str(a, "groupName"))
                    };
                case "set_webform_content":
                    return new GuidedCheck
                    {
                        Kind = "form_controls", ObjectType = type, ObjectName = name, Expected = GuidedParams.Str(a, "content"),
                        UserText = GuidedTexts.CheckFormControls(lang, name)
                    };
                case "create_object":
                    return new GuidedCheck
                    {
                        Kind = "object_exists", ObjectType = type, ObjectName = name, Expected = type,
                        UserText = GuidedTexts.CheckObjectExists(lang, type, name)
                    };
                case "create_subtype_group":
                    return new GuidedCheck
                    {
                        Kind = "object_exists", ObjectType = "Group", ObjectName = name, Expected = "Group",
                        UserText = GuidedTexts.CheckObjectExists(lang, "SubType Group", name)
                    };
                case "add_transaction_attribute":
                    {
                        var level = GuidedParams.Int(a, "levelIndex");
                        return new GuidedCheck
                        {
                            Kind = "attribute_in_transaction", ObjectType = "Transaction", ObjectName = name,
                            Target = GuidedParams.Str(a, "attributeName"), Detail = level?.ToString(),
                            Expected = GuidedParams.Str(a, "attributeName"),
                            ExpectedType = GuidedParams.Str(a, "dataType"),
                            ExpectedLength = GuidedParams.Int(a, "length") is int len && len > 0 ? len : (int?)null,
                            UserText = GuidedTexts.CheckAttributeInTransaction(lang, GuidedParams.Str(a, "attributeName"), name,
                                level == null ? null : level.ToString())
                        };
                    }
                case "add_transaction_level":
                    return new GuidedCheck
                    {
                        Kind = "level_in_transaction", ObjectType = "Transaction", ObjectName = name,
                        Target = GuidedParams.Str(a, "levelName"), Expected = GuidedParams.Str(a, "keyAttributeName"),
                        UserText = GuidedTexts.CheckLevelInTransaction(lang, GuidedParams.Str(a, "levelName"), name)
                    };
                case "add_variable":
                case "add_sdt_variable":
                    return new GuidedCheck
                    {
                        Kind = "variable_exists", ObjectType = type, ObjectName = name,
                        Target = GuidedParams.Str(a, "variableName"),
                        // Lo que define la variable: en qué se basa (atributo o SDT) y su tipo y largo.
                        Expected = GuidedParams.Str(a, "basedOnAttribute") ?? GuidedParams.Str(a, "sdtName"),
                        ExpectedType = GuidedParams.Str(a, "dataType"),
                        ExpectedLength = GuidedParams.Int(a, "length") is int varLen && varLen > 0 ? varLen : (int?)null,
                        UserText = GuidedTexts.CheckVariableExists(lang, GuidedParams.Str(a, "variableName"), name)
                    };
                case "update_object_property":
                    return new GuidedCheck
                    {
                        Kind = "property_value", ObjectType = type, ObjectName = name,
                        Detail = GuidedParams.Str(a, "propertyName"), Expected = GuidedParams.Str(a, "propertyValue"),
                        UserText = GuidedTexts.CheckPropertyValue(lang, GuidedPropertyNames.Display(GuidedParams.Str(a, "propertyName")),
                            GuidedParams.Str(a, "propertyValue"), name)
                    };
                case "set_part_content":
                    return new GuidedCheck
                    {
                        Kind = "code_in_part", ObjectType = type, ObjectName = name,
                        Detail = GuidedParams.Str(a, "partName"), Expected = GuidedParams.Str(a, "content"),
                        UserText = GuidedTexts.CheckCodeInPart(lang, GuidedParams.Str(a, "partName"), name)
                    };
                case "add_rule":
                    return new GuidedCheck
                    {
                        Kind = "code_in_part", ObjectType = type, ObjectName = name,
                        Detail = "RulesPart", Expected = GuidedParams.Str(a, "rule"),
                        UserText = GuidedTexts.CheckCodeInPart(lang, "RulesPart", name)
                    };
                case "add_event":
                    return new GuidedCheck
                    {
                        Kind = "event_present", ObjectType = type, ObjectName = name,
                        Target = GuidedParams.Str(a, "eventName"), Expected = GuidedParams.Str(a, "eventCode"),
                        UserText = GuidedTexts.CheckEventPresent(lang, GuidedParams.Str(a, "eventName"), name)
                    };
                case "table_manage_index":
                    return new GuidedCheck
                    {
                        Kind = "index_exists", ObjectType = type, ObjectName = name,
                        Target = GuidedParams.Str(a, "indexName"), Expected = GuidedParams.Str(a, "columns"),
                        UserText = GuidedTexts.CheckIndexExists(lang, GuidedParams.Str(a, "indexName"), name)
                    };
                default:
                    // Sin lectura para esta acción: no se da por hecha; la revisión lo pregunta.
                    return Unverifiable(a, lang);
            }
        }

        // Un subtipo por cada "Subtipo:Supertipo" del grupo.
        private static IEnumerable<GuidedCheck> SubtypeChecks(ToolCallEntry a, string lang)
        {
            var group = ActionTarget.NameOf(a);
            foreach (var spec in (GuidedParams.Str(a, "subtypes") ?? "").Split(','))
            {
                var colon = spec.IndexOf(':');
                var sub = (colon > 0 ? spec.Substring(0, colon) : spec).Trim();
                if (sub.Length == 0) continue;
                var super = colon > 0 ? spec.Substring(colon + 1).Trim() : "";
                yield return new GuidedCheck
                {
                    Kind = "subtype_in_group", ObjectType = "Group", ObjectName = group, Target = sub, Expected = super,
                    UserText = GuidedTexts.CheckSubtypeInGroup(lang, sub, super, group)
                };
            }
        }
    }
}
