using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>
    /// Describe un objeto generado por un patrón con todo lo necesario para leerlo con las tools existentes:
    /// nombre, tipo, módulo, rol (heurística por plantilla) y Parts legibles con la tool que las lee.
    /// </summary>
    public static class GeneratedObjectInfo
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GeneratedObjectInfo));

        // Part -> tool que la lee (las mismas que usa el cliente para objetos normales).
        private static readonly Dictionary<string, string> ReaderTool =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { GxPart.Source,    "get_source_part" },
                { GxPart.Rules,     "get_rules_part" },
                { GxPart.Events,    "get_events_part" },
                { GxPart.Variables, "get_variables_part" },
                { GxPart.WebForm,   "get_part_content (partName=WebFormPart) / get_form_layout" },
                { GxPart.Form,      "get_part_content (partName=FormPart)" },
                { GxPart.Table,     "get_transaction_attributes / get_part_content (partName=TablePart)" },
                { GxPart.Index,     "get_part_content (partName=IndexPart)" },
                { GxPart.Sdt,       "get_sdt_structure / get_sdt_items" },
                { GxPart.ServiceSource, "get_part_content (partName=ServiceGroupSourcePart)" },
                { GxPart.Documentation, "get_part_content (partName=DocumentationPart)" },
            };

        public static object Describe(KBObject obj, string parentName,
            IEnumerable<PatternObjectTemplate> templates, bool includeRole,
            IEnumerable<PatternObjectTemplate> settingsTemplates = null)
        {
            string type = PatternAccess.TypeName(obj);
            var parts = new List<string>(KbObjectPartRegistry.GetParts(type));
            if (KbObjectPartRegistry.HasPart(type, GxPart.Documentation)) parts.Add(GxPart.Documentation);

            var readable = parts.Select(p => new
            {
                part = p,
                readWith = ReaderTool.TryGetValue(p, out var t) ? t : "get_part_content"
            }).ToList();

            var rr = includeRole
                ? PatternRoleMatcher.Resolve(parentName, type, obj.Name, settingsTemplates, templates)
                : new PatternRoleMatcher.RoleResult();
            List<string> roles = rr.Roles;
            if (includeRole)
                Log.Info($"[Patterns][Rol] '{obj.Name}' ({type}, padre '{parentName}'): plantilla={rr.Template ?? "(ninguna)"} origen={rr.Source ?? "(sin coincidencia)"} rol={(roles.Count > 0 ? string.Join(",", roles) : "null")}");

            return new
            {
                name = obj.Name,
                type,
                module = obj.Module?.Name,
                role = roles.Count > 0 ? roles[0] : null,
                roleCandidates = roles.Count > 1 ? roles : null,
                roleSource = roles.Count > 0 ? rr.Source : null,
                roleTemplate = roles.Count > 0 ? rr.Template : null,
                readableParts = readable,
                readHint = readable.Count > 0
                    ? "Lee cada Part con la tool indicada pasando objectName y objectType."
                    : "Tipo sin Parts de código en el registro: usa get_object_properties; si tiene WebForm, get_form_layout."
            };
        }
    }
}
