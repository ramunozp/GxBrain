using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Agrupa por objeto lo que falta en la revisión con solo lectura. Si el plan crea un objeto y ese objeto no existe,
    /// sale una sola línea con lo que lleva dentro (atributos, variables, código...) en vez de cada comprobación. Si el
    /// objeto existe, cada comprobación faltante va en su línea. Función pura: recibe las comprobaciones ya evaluadas.
    /// </summary>
    public static class GuidedReviewGrouping
    {
        public sealed class Result
        {
            /// <summary>Líneas de lo que falta, en el orden del plan (sin el guion inicial).</summary>
            public List<string> Lines { get; } = new List<string>();

            /// <summary>Objetos con algo pendiente: un objeto cuenta una vez, aunque le falten varias cosas.</summary>
            public int PendingObjects { get; set; }

            /// <summary>Atributos con algo pendiente, contados aparte de los objetos.</summary>
            public int PendingAttributes { get; set; }
        }

        /// <param name="actions">Acciones del plan (de donde salen los objetos que se crean y lo que llevan).</param>
        /// <param name="missing">Comprobaciones que no se cumplen, con su texto.</param>
        /// <param name="language">es, en o pt.</param>
        public static Result Group(IList<ToolCallEntry> actions, IList<KeyValuePair<GuidedCheck, string>> missing, string language)
        {
            var result = new Result();
            var list = actions ?? new List<ToolCallEntry>();
            if (missing == null) return result;

            // Objetos que el plan crea, por nombre (el primero gana).
            var creates = new Dictionary<string, ToolCallEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in list)
            {
                if (a == null || !IsCreate(a)) continue;
                var name = ActionTarget.NameOf(a);
                if (string.IsNullOrEmpty(name) || creates.ContainsKey(name)) continue;
                creates[name] = a;
            }

            // Un objeto creado cuya comprobación de existencia falla: todavía no existe.
            var absent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in missing)
            {
                var c = kv.Key;
                if (c != null && c.Kind == "object_exists" && !string.IsNullOrEmpty(c.ObjectName) && creates.ContainsKey(c.ObjectName))
                    absent.Add(c.ObjectName);
            }

            var pendingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pendingAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new TouchedTargets(list);
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int anonymous = 0;
            foreach (var kv in missing)
            {
                var name = kv.Key?.ObjectName;
                if (string.IsNullOrEmpty(name))
                {
                    anonymous++;
                    result.Lines.Add(kv.Value);
                    continue;
                }
                (targets.IsAttribute(kv.Key.ObjectType, name) ? pendingAttributes : pendingNames).Add(name);
                if (absent.Contains(name))
                {
                    if (emitted.Add(name)) result.Lines.Add(ObjectLine(creates[name], list, name, language));
                    continue;
                }
                result.Lines.Add(kv.Value);
            }
            result.PendingObjects = pendingNames.Count + anonymous;
            result.PendingAttributes = pendingAttributes.Count;
            return result;
        }

        private static bool IsCreate(ToolCallEntry a)
        {
            var tool = ToolNameNormalizer.Normalize(a.Tool) ?? string.Empty;
            return string.Equals(tool, "create_object", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase);
        }

        // «Falta crear Transaction `X` (con sus 8 atributos y sus reglas)».
        private static string ObjectLine(ToolCallEntry create, IList<ToolCallEntry> list, string name, string language)
        {
            var isGroup = string.Equals(ToolNameNormalizer.Normalize(create.Tool), "create_subtype_group", StringComparison.OrdinalIgnoreCase);
            var type = isGroup ? "SubType Group" : ActionTarget.SdkTypeName(GuidedParams.Str(create, "objectType") ?? string.Empty);
            return GuidedTexts.ObjectToCreate(language, type, name, PartsOf(list, name, language));
        }

        // Lo que lleva el objeto según el plan: cantidades de atributos, variables, niveles e índices, y si hay reglas, eventos, código o formulario.
        private static List<string> PartsOf(IList<ToolCallEntry> list, string name, string language)
        {
            int attributes = 0, variables = 0, levels = 0, indexes = 0;
            bool rules = false, events = false, code = false, form = false;
            foreach (var a in list)
            {
                if (a == null || !string.Equals(ActionTarget.NameOf(a), name, StringComparison.OrdinalIgnoreCase)) continue;
                var tool = (ToolNameNormalizer.Normalize(a.Tool) ?? string.Empty).ToLowerInvariant();
                switch (tool)
                {
                    case "add_transaction_attribute": attributes++; break;
                    case "add_variable":
                    case "add_sdt_variable": variables++; break;
                    case "add_transaction_level": levels++; break;
                    case "table_manage_index": indexes++; break;
                    case "add_rule": rules = true; break;
                    case "add_event": events = true; break;
                    case "set_part_content": code = true; break;
                    case "set_webform_content": form = true; break;
                }
            }
            var parts = new List<string>();
            if (attributes > 0) parts.Add(GuidedTexts.PartCounted(language, "attribute", attributes));
            if (variables > 0) parts.Add(GuidedTexts.PartCounted(language, "variable", variables));
            if (levels > 0) parts.Add(GuidedTexts.PartCounted(language, "level", levels));
            if (indexes > 0) parts.Add(GuidedTexts.PartCounted(language, "index", indexes));
            if (rules) parts.Add(GuidedTexts.PartPlain(language, "rules"));
            if (events) parts.Add(GuidedTexts.PartPlain(language, "events"));
            if (code) parts.Add(GuidedTexts.PartPlain(language, "code"));
            if (form) parts.Add(GuidedTexts.PartPlain(language, "form"));
            return parts;
        }
    }
}
