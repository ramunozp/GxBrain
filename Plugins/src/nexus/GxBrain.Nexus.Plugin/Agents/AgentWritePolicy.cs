using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Agents
{
    /// <summary>Clasificación de una tool según el registro real (la decide quien llama).</summary>
    public enum AgentToolKind
    {
        /// <summary>No existe en el registro ni es una tool sintética conocida.</summary>
        Unknown,
        /// <summary>Tool de solo lectura del registro.</summary>
        Read,
        /// <summary>Tool de escritura del registro (IsReadOnly = false).</summary>
        Write
    }

    /// <summary>Camino por el que llega la acción de un agente.</summary>
    public enum AgentCallPath
    {
        /// <summary>Llamada MCP en vivo durante el razonamiento del agente (tools/call, flush en vivo).</summary>
        LiveMcp,
        /// <summary>Acción devuelta en <c>resp.Actions</c> / validate_plan; el coordinador la ejecuta al final
        /// (si el agente es commented, el código se convierte a comentario antes de ejecutar).</summary>
        FinalActions
    }

    public sealed class AgentPolicyDecision
    {
        private AgentPolicyDecision(bool allowed, string reason) { Allowed = allowed; Reason = reason; }
        public bool Allowed { get; }
        public string Reason { get; }
        public static AgentPolicyDecision Allow(string reason = null) => new AgentPolicyDecision(true, reason);
        public static AgentPolicyDecision Deny(string reason) => new AgentPolicyDecision(false, reason);
        public void Deconstruct(out bool allowed, out string reason) { allowed = Allowed; reason = Reason; }
    }

    /// <summary>
    /// ÚNICA fuente de verdad de qué puede escribir un agente autónomo ("activar = autorizar", issue #5).
    ///
    /// Política: un agente ON puede escribir SIN aprobación del usuario, pero solo (a) con las tools de
    /// <see cref="AllowedWriteTools"/> y (b) sobre el objeto que lo disparó (<see cref="AgentWriteContext"/>).
    /// Las llamadas del chat del usuario NO pasan por aquí.
    ///
    /// Criterio de la lista de escritura permitida: tools que modifican contenido o estructura DENTRO de un
    /// único objeto existente identificado por 'objectName' (código, variables, atributos/niveles de
    /// Transaction, ítems de SDT, índices). Quedan fuera por diseño:
    ///  - create_object / create_datastore / import_xpz / create_* de diseño: el objeto destino es otro
    ///    (nuevo) o no hay objeto destino; incumplen "solo el objeto que lo disparó". Decisión: SIEMPRE
    ///    rechazado para agentes.
    ///  - delete_object / rename_object / move_object_to_folder / restore_object / empty_recycle_bin:
    ///    destructivas o cambian la identidad del objeto.
    ///  - update_object_property, set_webform_content, set_usercontrol_source, add_theme_*,
    ///    add_urlrewrite_rule, add_external_method, add_dataselector_condition, add_menu_option, apply_design:
    ///    ningún agente las usa hoy; se agregan aquí (una línea) si hace falta.
    ///  - remove_transaction_attribute con deleteGlobal=true: borra el atributo en toda la KB.
    ///
    /// Sin estado estático mutable: solo conjuntos inmutables (static readonly, nunca modificados).
    /// </summary>
    public static class AgentWritePolicy
    {
        private static readonly GxLogger Log = GxLogger.For<AgentWriteContext>();

        /// <summary>Tools de escritura que un agente puede usar (siempre sobre el objeto disparador).</summary>
        private static readonly HashSet<string> AllowedWriteSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "suggest_code_hunks",
            "set_part_content", "add_rule", "add_event",
            "add_variable", "add_sdt_variable", "update_variable", "remove_variable",
            "add_transaction_attribute", "remove_transaction_attribute", "add_transaction_level",
            "add_sdt_item", "add_sdt_level",
            "table_manage_index"
        };

        /// <summary>Lista única de tools de escritura permitidas a agentes (solo lectura).</summary>
        public static IReadOnlyCollection<string> AllowedWriteTools => AllowedWriteSet;

        // Escritura de código ACTIVO "completa" (reemplaza la part entera / agrega regla o evento).
        // Con commented:true un agente solo puede proponer código vía suggest_code_hunks en vivo; en el
        // camino de acciones finales estas tools se convierten a comentario antes de ejecutarse.
        private static readonly HashSet<string> FullRewriteTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "set_part_content", "add_rule", "add_event"
        };

        // Tools sintéticas del servidor MCP (no están en el registro).
        private static readonly HashSet<string> AllowedSyntheticTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "get_context", "validate_plan", "get_plan_status"
        };

        private static readonly HashSet<string> DeniedSyntheticTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "apply_plan", "propose_phases", "confirm_phases", "get_phase_status", "abort_phases", "generate_kb_report"
        };

        /// <summary>true si la tool (nombre del registro) está en la lista única de escritura permitida.</summary>
        public static bool IsAllowedWriteTool(string toolName)
            => !string.IsNullOrWhiteSpace(toolName) && AllowedWriteSet.Contains(ToolNameNormalizer.Normalize(toolName));

        /// <summary>Clasifica una tool contra el registro real.</summary>
        public static AgentToolKind Classify(IGxToolsWrapper tools, string toolName)
        {
            if (tools == null || string.IsNullOrWhiteSpace(toolName)) return AgentToolKind.Unknown;
            var name = ToolNameNormalizer.Normalize(toolName);
            bool exists = tools.GetAvailableToolNames().Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (!exists) return AgentToolKind.Unknown;
            return tools.IsWriteTool(name) ? AgentToolKind.Write : AgentToolKind.Read;
        }

        /// <summary>true si la tool sintética se ofrece (tools/list) a agentes.</summary>
        public static bool IsSyntheticListedForAgent(string toolName)
            => !string.IsNullOrWhiteSpace(toolName) && AllowedSyntheticTools.Contains(ToolNameNormalizer.Normalize(toolName));

        /// <summary>true si una tool del registro debe aparecer en tools/list para el agente del contexto (sin chequear objeto).</summary>
        public static bool IsListedForAgent(string toolName, AgentToolKind kind, AgentWriteContext ctx)
        {
            if (ctx == null || kind == AgentToolKind.Unknown) return false;
            if (kind == AgentToolKind.Read) return true;
            var name = ToolNameNormalizer.Normalize(toolName);
            if (!IsAllowedWriteTool(name)) return false;
            if (ctx.Commented && FullRewriteTools.Contains(name)) return false;
            if (!ctx.Commented && string.Equals(name, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>Decide si el agente del contexto puede ejecutar 'toolName' con 'args'.</summary>
        public static AgentPolicyDecision Evaluate(string toolName, IDictionary<string, object> args,
            AgentWriteContext ctx, AgentToolKind kind, AgentCallPath path = AgentCallPath.LiveMcp)
        {
            var d = EvaluateCore(toolName, args, ctx, kind, path);
            if (!d.Allowed)
                Log.Warn($"[AgentWritePolicy] RECHAZADO ({ctx}) tool='{toolName}' camino={path}: {d.Reason}");
            return d;
        }

        /// <summary>Evalúa una lista de acciones finales (resp.Actions / plan de validate_plan); devuelve una decisión por acción.</summary>
        public static List<(ToolCallEntry action, AgentPolicyDecision decision)> EvaluateActions(
            IEnumerable<ToolCallEntry> actions, AgentWriteContext ctx, Func<string, AgentToolKind> classify)
        {
            var result = new List<(ToolCallEntry, AgentPolicyDecision)>();
            foreach (var a in actions ?? Enumerable.Empty<ToolCallEntry>())
            {
                var kind = classify != null ? classify(a?.Tool) : AgentToolKind.Unknown;
                result.Add((a, Evaluate(a?.Tool, a?.Parameters, ctx, kind, AgentCallPath.FinalActions)));
            }
            return result;
        }

        private static AgentPolicyDecision EvaluateCore(string toolName, IDictionary<string, object> args,
            AgentWriteContext ctx, AgentToolKind kind, AgentCallPath path)
        {
            if (ctx == null)
                return AgentPolicyDecision.Deny("sin contexto de agente: no se puede atribuir la llamada (se rechaza por seguridad).");
            if (ctx.IsRevoked)
                return AgentPolicyDecision.Deny("el agente fue desactivado (/agent off).");
            if (string.IsNullOrWhiteSpace(toolName))
                return AgentPolicyDecision.Deny("falta el nombre de la tool.");

            var name = ToolNameNormalizer.Normalize(toolName);

            if (DeniedSyntheticTools.Contains(name))
                return AgentPolicyDecision.Deny($"'{name}' pertenece al flujo del chat/terminal y no está disponible para agentes autónomos.");
            if (AllowedSyntheticTools.Contains(name))
                return AgentPolicyDecision.Allow("tool sintética de solo planificación/lectura.");

            if (kind == AgentToolKind.Unknown)
                return AgentPolicyDecision.Deny($"'{name}' no figura en la lista de tools permitidas para agentes.");
            if (kind == AgentToolKind.Read)
                return AgentPolicyDecision.Allow("lectura.");

            // ── Escritura ──
            if (!IsAllowedWriteTool(name))
                return AgentPolicyDecision.Deny($"'{name}' no está en la lista de escritura permitida para agentes.");

            if (path == AgentCallPath.LiveMcp)
            {
                bool isFullRewrite = FullRewriteTools.Contains(name);
                bool isHunks = string.Equals(name, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase);
                if (ctx.Commented && isFullRewrite)
                    return AgentPolicyDecision.Deny($"el agente es 'commented': en vivo solo puede proponer código con suggest_code_hunks, no con '{name}'.");
                if (!ctx.Commented && isHunks)
                    return AgentPolicyDecision.Deny("el agente es 'commented: false': debe escribir código activo (set_part_content/add_rule/add_event), no suggest_code_hunks.");
            }

            if (string.Equals(name, "remove_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                && IsTrue(GetArg(args, "deleteGlobal")))
                return AgentPolicyDecision.Deny("deleteGlobal=true borra el atributo en toda la KB (fuera del objeto disparador).");

            var target = GetArg(args, "objectName");
            if (string.IsNullOrWhiteSpace(target))
                return AgentPolicyDecision.Deny("la acción no indica 'objectName': no se puede verificar que sea el objeto disparador.");
            if (!string.Equals(target.Trim(), ctx.ObjectName, StringComparison.OrdinalIgnoreCase))
                return AgentPolicyDecision.Deny($"escritura sobre '{target}', fuera del objeto disparador '{ctx.ObjectName}'.");

            var targetType = GetArg(args, "objectType");
            if (!string.IsNullOrWhiteSpace(targetType)
                && !string.Equals(targetType.Trim(), ctx.ObjectType, StringComparison.OrdinalIgnoreCase))
                return AgentPolicyDecision.Deny($"escritura sobre tipo '{targetType}', el objeto disparador es '{ctx.ObjectType}'.");

            return AgentPolicyDecision.Allow("escritura permitida sobre el objeto disparador.");
        }

        private static string GetArg(IDictionary<string, object> args, string key)
        {
            if (args == null) return null;
            foreach (var kv in args)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value is JToken jt ? jt.ToString() : kv.Value?.ToString();
            return null;
        }

        private static bool IsTrue(string v)
            => string.Equals(v?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }
}
