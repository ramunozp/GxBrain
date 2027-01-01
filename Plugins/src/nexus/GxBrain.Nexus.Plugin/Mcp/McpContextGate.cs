using System;
using System.Collections.Generic;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Protocol;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Clientes externos (Claude Code, opencode terminal): no se escribe sin haber pedido antes el contexto
    /// (get_context) en los últimos <see cref="Window"/>. Lógica pura; el estado lo guarda McpHttpServer.
    /// </summary>
    public static class McpContextGate
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(McpContextGate));

        public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);

        public const string RequiredMessage =
            "Antes de escribir, llama get_context con el pedido del usuario (trae skills, RAG y el objeto real). " +
            "Luego validate_plan y apply_plan.";

        // Tools con IsReadOnly=false en ToolRegistry, copy_variables y las sintéticas que escriben.
        private static readonly HashSet<string> WriteTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "create_datastore", "create_object", "delete_object", "move_object_to_folder", "rename_object",
            "apply_design", "create_design", "create_home", "create_masterpage", "cleanup_design", "import_template",
            "add_external_method", "add_event", "add_rule", "add_sdt_variable", "add_variable", "copy_variables",
            "remove_variable", "set_part_content", "suggest_code_hunks", "update_object_property", "update_variable",
            "empty_recycle_bin", "restore_object", "add_sdt_item", "add_sdt_level", "add_transaction_attribute",
            "add_transaction_level", "remove_transaction_attribute", "table_manage_index", "add_dataselector_condition",
            "add_menu_option", "add_theme_color", "add_theme_style", "add_urlrewrite_rule", "set_usercontrol_source",
            "set_webform_content", "import_xpz", "create_subtype_group", "add_subtype", "apply_plan", "abort_phases"
        };

        /// <summary>Externo = servidor compartido (no de agente) y origen distinto de "chat" (sin header incluido).</summary>
        public static bool IsExternal(bool isAgentServer, string origin)
            => !isAgentServer && !string.Equals(origin, "chat", StringComparison.OrdinalIgnoreCase);

        public static bool IsWriteTool(string name)
            => !string.IsNullOrWhiteSpace(name) && WriteTools.Contains(ToolNameNormalizer.Normalize(name));

        /// <summary>table_manage_index con action='list' (o sin action) solo lee, igual que en el chat.</summary>
        public static bool IsReadOnlyCall(string name, IDictionary<string, object> arguments)
        {
            if (!string.Equals(ToolNameNormalizer.Normalize(name), "table_manage_index", StringComparison.OrdinalIgnoreCase))
                return false;
            object action = null;
            arguments?.TryGetValue("action", out action);
            var text = action?.ToString();
            return string.IsNullOrWhiteSpace(text) || string.Equals(text, "list", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>null = la llamada puede seguir; distinto de null = error a devolver sin ejecutar la tool.</summary>
        public static McpToolCallResult CheckBlocked(string toolName, IDictionary<string, object> arguments,
            bool isAgentServer, string origin, DateTime? lastContextUtc, DateTime nowUtc)
        {
            if (!IsExternal(isAgentServer, origin)) return null;

            var isValidate = string.Equals(ToolNameNormalizer.Normalize(toolName), "validate_plan", StringComparison.OrdinalIgnoreCase);
            if (!isValidate && (!IsWriteTool(toolName) || IsReadOnlyCall(toolName, arguments))) return null;

            if (lastContextUtc.HasValue && nowUtc - lastContextUtc.Value <= Window) return null;

            Log.Warn($"[MCP] tools/call '{toolName}' rechazada: cliente externo sin get_context en los últimos {Window.TotalMinutes:F0} minutos.");
            return new McpToolCallResult
            {
                Content = new List<McpContent> { new McpContent { Type = "text", Text = RequiredMessage } },
                IsError = true
            };
        }
    }
}
