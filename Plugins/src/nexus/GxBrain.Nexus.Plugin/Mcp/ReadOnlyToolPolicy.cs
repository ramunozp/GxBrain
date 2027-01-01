using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Política única de solo lectura para las tools de la KB. Con solo lectura activado, el envoltorio
    /// <see cref="GxToolsWrapper"/> consulta esta clase antes de ejecutar cualquier tool. Lógica pura, sin estado:
    /// lo que no esté en <see cref="AllowedReadTools"/> se rechaza (incluidas las tools nuevas no clasificadas).
    /// </summary>
    public static class ReadOnlyToolPolicy
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(ReadOnlyToolPolicy));

        /// <summary>Tools que solo leen la KB (o no tocan la KB). Lista explícita: cualquier otra se rechaza.</summary>
        public static readonly ToolNameSet AllowedReadTools = new ReadOnlySet(new[]
        {
            "check_object_exists", "close_deleted_editors", "describe_control", "describe_design", "dump_dso",
            "find_attribute_usage", "find_wwp_usage", "generate_kb_documentation", "get_active_environment",
            "get_available_parts", "get_design_class", "get_domain_values", "get_events_part", "get_form_layout",
            "get_generated_objects_for_instance", "get_instance_for_generated_object", "get_kb_info",
            "get_object_context", "get_object_history", "get_object_properties", "get_object_type",
            "get_object_version", "get_part_content", "get_pattern_definition", "get_pattern_instance",
            "get_recent_history", "get_rules_part", "get_sdt_items", "get_sdt_structure", "get_source_part",
            "get_subtype_group", "get_transaction_attributes", "get_transaction_levels", "get_usage_stats",
            "get_variables_part", "get_wwp_settings", "list_controls", "list_designs", "list_dsos",
            "list_objects_by_type", "list_open_objects", "list_pattern_instances", "list_recycle_bin",
            "open_kb_objects", "open_xpz_objects", "read_xpz", "search_history", "search_kb_objects",
            // Solo lectura bajo condición: validate_part_syntax sin pendingVariables; table_manage_index con action list.
            "validate_part_syntax", "table_manage_index",
            // Login: no tocan la KB (sin ellos no hay forma de iniciar sesión con solo lectura activado).
            "gxbrain_login", "gxbrain_login_status", "gxbrain_whoami", "gxbrain_logout"
        });

        /// <summary>Tools clasificadas como escritura: se rechazan con solo lectura (y no se ejecutan).</summary>
        public static readonly ToolNameSet KnownWriteTools = new ReadOnlySet(new[]
        {
            "add_dataselector_condition", "add_event", "add_external_method", "add_menu_option", "add_rule",
            "add_sdt_item", "add_sdt_level", "add_sdt_variable", "add_subtype", "add_theme_color", "add_theme_style",
            "add_transaction_attribute", "add_transaction_level", "add_urlrewrite_rule", "add_variable", "apply_design",
            "cleanup_design", "create_datastore", "create_design", "create_home", "create_masterpage", "create_object", "import_template",
            "create_subtype_group", "delete_object", "empty_recycle_bin", "import_xpz", "move_object_to_folder",
            "remove_transaction_attribute", "remove_variable", "rename_object", "restore_object", "set_part_content",
            "set_usercontrol_source", "set_webform_content", "suggest_code_hunks", "table_manage_index",
            "update_object_property", "update_variable",
            // Escriben archivos fuera de la KB o guardan documentación: también se bloquean.
            "export_objects_xpz", "export_refs_xpz", "save_kb_documentation",
            // Internas de validación/ejecución: escriben temporales o la KB.
            "copy_variables", "build_transaction", "delete_objects", "validate_in_memory",
            "create_temp_attributes", "delete_temporaries", "batch_scope", "probe_rollback"
        });

        /// <summary>
        /// Null si la tool puede ejecutarse con solo lectura; si no, el motivo del rechazo.
        /// </summary>
        public static string Check(string toolName, IReadOnlyDictionary<string, object> parameters)
        {
            var name = (toolName ?? string.Empty).Trim();
            if (name.Length == 0) return "tool sin nombre";

            if (string.Equals(name, "validate_part_syntax", StringComparison.OrdinalIgnoreCase))
            {
                return HasPendingVariables(parameters) ? "validate_part_syntax con pendingVariables escribe temporales" : null;
            }
            if (string.Equals(name, "table_manage_index", StringComparison.OrdinalIgnoreCase))
            {
                return IsListAction(parameters) ? null : "table_manage_index sin action=list";
            }
            if (AllowedReadTools.Contains(name)) return null;
            if (KnownWriteTools.Contains(name)) return "escritura";

            Log.Warn($"[ReadOnly] tool '{name}' no clasificada: se rechaza con solo lectura.");
            return "tool no clasificada";
        }

        /// <summary>Texto que recibe el modelo cuando una tool se bloquea por solo lectura.</summary>
        public static string BlockedMessage(string toolName, string reason)
            => $"Modo solo lectura activado: la tool '{toolName}' no se ejecuta ({reason}). " +
               "Lee la KB, diseña el plan y guía los pasos; no se escribe nada en la KB.";

        // Igual que McpContextGate.IsReadOnlyCall: sin action o action=list solo lee.
        private static bool IsListAction(IReadOnlyDictionary<string, object> parameters)
        {
            object action = null;
            parameters?.TryGetValue("action", out action);
            var text = action?.ToString();
            return string.IsNullOrWhiteSpace(text) || string.Equals(text, "list", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasPendingVariables(IReadOnlyDictionary<string, object> parameters)
        {
            if (parameters == null || !parameters.TryGetValue("pendingVariables", out var value) || value == null)
                return false;
            var text = value.ToString().Trim();
            return text.Length > 0 && text != "[]" && text != "null";
        }

        /// <summary>Conjunto de nombres sin distinguir mayúsculas. Sin estado mutable tras la construcción.</summary>
        public interface ToolNameSet
        {
            bool Contains(string name);
            IEnumerable<string> Names { get; }
        }

        private sealed class ReadOnlySet : ToolNameSet
        {
            private readonly HashSet<string> _names;
            public ReadOnlySet(IEnumerable<string> names)
            {
                _names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            }
            public bool Contains(string name) => !string.IsNullOrEmpty(name) && _names.Contains(name);
            public IEnumerable<string> Names => _names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        }
    }
}
