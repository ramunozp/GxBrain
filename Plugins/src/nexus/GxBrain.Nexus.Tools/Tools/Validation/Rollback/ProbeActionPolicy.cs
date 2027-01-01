using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Qué acciones admite la prueba y cuáles dejan rastro fuera de la transacción. Lógica pura.</summary>
    public static class ProbeActionPolicy
    {
        /// <summary>Escriben fuera de la KB de un modo que la transacción no puede deshacer.</summary>
        private static readonly HashSet<string> Rejected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "empty_recycle_bin", "restore_object", "cleanup_design", "probe_rollback"
        };

        /// <summary>Al guardarse generan archivos fuera de la transacción (X5): necesitan otra validación.</summary>
        private static readonly HashSet<string> RejectedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "UserControl",
#if !GX16
            "URLRewrite", "Theme", "DesignSystem", "DSO", "Image",
#endif
        };

        private static readonly Dictionary<string, string> TypeOfTool = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "set_usercontrol_source", "UserControl" }, { "add_urlrewrite_rule", "URLRewrite" },
            { "add_theme_color", "Theme" }, { "add_theme_style", "Theme" }
        };

        /// <summary>Se ejecutan, pero pueden escribir archivos: se declara.</summary>
        private static readonly HashSet<string> WritesOutside = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "export_objects_xpz", "export_refs_xpz", "save_kb_documentation", "create_design", "import_template",
            "apply_design", "create_home", "create_masterpage", "import_xpz", "set_usercontrol_source"
        };

        /// <summary>Normaliza las acciones; devuelve el motivo de rechazo o null.</summary>
        public static string Prepare(IList<ToolCallEntry> actions, Func<string, IKbTool> find, List<string> warnings)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (string.IsNullOrWhiteSpace(action?.Tool)) return $"La acción {i} no tiene 'tool'.";
                action.Tool = ToolNameNormalizer.Normalize(action.Tool);
                if (Rejected.Contains(action.Tool) || InternalToolNames.IsInternal(action.Tool))
                    return $"La acción {i} usa '{action.Tool}', que no se admite en la prueba.";
                var tool = find(action.Tool);
                if (tool == null) return $"La acción {i} usa '{action.Tool}', que no está registrada.";
                if (tool.IsReadOnly) return $"La acción {i} usa '{action.Tool}', que es de lectura.";

                if (action.Parameters == null) action.Parameters = new Dictionary<string, object>();
                if (!TypeOfTool.TryGetValue(action.Tool, out var type))
                    type = action.Parameters.TryGetValue("objectType", out var given) ? given?.ToString() : null;
                if (type != null && RejectedTypes.Contains(type.Trim()))
                    return $"La acción {i} guarda un '{type}', que genera archivos fuera de la transacción: no se admite en la prueba.";
                action.Parameters.Remove(UndoParameters.Capture);
                action.Parameters.Remove(UndoParameters.Restore);
                // La papelera vive fuera de la transacción de la KB.
                if (action.Tool == "delete_object") action.Parameters["skipRecycleBin"] = true;
                if (WritesOutside.Contains(action.Tool))
                {
                    var warning = $"'{action.Tool}' puede escribir archivos que deshacer no revierte: ver la sección 'archivos'.";
                    if (!warnings.Contains(warning)) warnings.Add(warning);
                }
            }
            return null;
        }
    }
}
