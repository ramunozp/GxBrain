using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    /// <summary>
    /// Decide, por grupo (objeto), si se puede validar en memoria o si necesita temporales. En memoria no
    /// existe nada de lo que el plan todavía no grabó (salvo los atributos temporales del propio grupo), así que el grupo tiene que estar aislado del resto.
    /// </summary>
    public static class InMemoryEligibility
    {
        private const string Procedure = "Procedure";
        private const string Transaction = "Transaction";
        private const string Module = "Module";
        private const string Move = "move_object_to_folder";

        private static readonly Regex VariableRef = new Regex(@"&\w+", RegexOptions.Compiled);
        private static readonly Regex Identifier = new Regex(@"[\p{L}_][\p{L}\p{Nd}_]*", RegexOptions.Compiled);

        // Parámetros cuyo valor puede nombrar otros objetos o atributos.
        private static readonly string[] ReferenceKeys =
            { "content", "rule", "eventCode", "code", "sdtName", "basedOnAttribute", "basedOnDomain", "attributeName",
              "condition", "targetObject", "hunks" };

        /// <summary>
        /// null = se puede validar en memoria; si no, el motivo para usar temporales.
        /// 'sharedAttributes': atributos del plan que existen grabados como temporales mientras se valida
        /// (ver DryRunEngine.SharedTemps.cs); una dependencia a través de ellos no impide validar en memoria.
        /// </summary>
        public static string FallbackReason(string objName, string objType,
            IList<ToolCallEntry> group, IEnumerable<ToolCallEntry> otherActions,
            ICollection<string> sharedAttributes = null)
        {
            bool isNew = group.Any(a => Tool(a) == "create_object");
            bool isTransaction = Is(objType, Transaction);
            bool isNewModule = isNew && Is(objType, Module);
            if (!Is(objType, Procedure) && !isTransaction && !isNewModule) return "tipo-no-soportado:" + objType;
            if (isTransaction && !isNew) return "transaccion-existente";

            foreach (var a in group)
            {
                if (isNewModule && Tool(a) != "create_object" && Tool(a) != Move)
                    return "accion-no-soportada:" + Tool(a);
                switch (Tool(a))
                {
                    // Cambiar de módulo o carpeta no altera la validación del objeto.
                    case Move:
                    case "create_object":
                    case "add_variable":
                    case "add_rule":
                        break;
                    case "add_event":
                        if (!isTransaction) return "accion-no-soportada:add_event";
                        break;
                    case "set_part_content":
                        var part = Read(a, "partName");
                        if (!(Is(part, "RulesPart") || Is(part, isTransaction ? "EventsPart" : "SourcePart")))
                            return "part-no-soportada:" + part;
                        break;
                    case "add_transaction_attribute":
                    case "add_transaction_level":
                        if (!isTransaction) return "accion-no-soportada:" + Tool(a);
                        break;
                    case "table_manage_index":
                        if (!isTransaction) return "accion-no-soportada:" + Tool(a);
                        // Un nombre de índice que otro objeto del plan también toca solo se ve revisando ambos juntos.
                        var index = Read(a, "indexName")?.Trim();
                        if (index != null && (otherActions ?? Enumerable.Empty<ToolCallEntry>()).Any(o =>
                                o != null && Tool(o) == "table_manage_index" && Is(Read(o, "indexName")?.Trim(), index)))
                            return "indice-compartido-en-plan:" + index;
                        break;
                    default:
                        return "accion-no-soportada:" + Tool(a);
                }
            }

            var others = (otherActions ?? Enumerable.Empty<ToolCallEntry>()).Where(a => a != null).ToList();
            // Un atributo que este grupo crea y otra acción modifica tiene que existir como temporal.
            var provided = new HashSet<string>(Defines(group), StringComparer.OrdinalIgnoreCase);
            var changed = others.FirstOrDefault(a => Tool(a) == "update_object_property"
                && Read(a, "objectName") is string n && provided.Contains(n)
                && (Read(a, "objectType") == null || Is(Read(a, "objectType"), ActionTarget.AttributeType)));
            if (changed != null) return "atributo-modificado-por-el-plan:" + Read(changed, "objectName");
            // Si otro grupo se mueve a este módulo y termina usando temporales, necesita el módulo temporal.
            if (isNewModule && others.Any(a => Tool(a) == Move
                    && (Read(a, "targetFolder")?.Split('.').Contains(objName, StringComparer.OrdinalIgnoreCase) ?? false)))
                return "destino-de-movimientos";
            var available = new HashSet<string>(sharedAttributes ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var defined = new HashSet<string>(Defines(others), StringComparer.OrdinalIgnoreCase);
            // Solo una Transaction nueva renombra sus referencias a los temporales compartidos.
            var shared = References(group).FirstOrDefault(n => defined.Contains(n)
                && !(isTransaction && available.Contains(n)));
            if (shared != null) return "depende-del-plan:" + shared;
            var used = new HashSet<string>(References(others), StringComparer.OrdinalIgnoreCase);
            var referenced = Defines(group).FirstOrDefault(n => used.Contains(n) && !available.Contains(n));
            return referenced != null ? "referenciado-por-el-plan:" + referenced : null;
        }

        /// <summary>
        /// Un rechazo en memoria solo es concluyente en un Procedure nuevo. En una copia de un objeto
        /// existente, o en una Transaction (atributos con nombre temporal), se confirma con temporales.
        /// </summary>
        public static bool RejectionNeedsConfirmation(string objType, IList<ToolCallEntry> group)
            => !Is(objType, Procedure) || group.All(a => Tool(a) != "create_object");

        // Nombres que el grupo crea, renombra, borra o cambia: fuera de él todavía no están así en la KB.
        private static IEnumerable<string> Defines(IEnumerable<ToolCallEntry> actions)
        {
            foreach (var a in actions)
            {
                var tool = Tool(a);
                foreach (var key in new[] { "objectName", "groupName", "newName", "newObjectName" })
                    if (Read(a, key) is string name) yield return name;
                if (ActionTarget.AutoKeyAttributeName(a) is string autoKey) yield return autoKey;
                if (Read(a, "attributeName") is string attr
                    && (tool == "remove_transaction_attribute" || Read(a, "dataType") != null))
                    yield return attr;
                if (tool == "add_transaction_level" && Read(a, "keyAttributeName") is string levelKey)
                    yield return levelKey;
            }
        }

        internal static IEnumerable<string> References(IEnumerable<ToolCallEntry> actions)
        {
            foreach (var a in actions)
                foreach (var key in ReferenceKeys)
                {
                    if (!(Read(a, key) is string value)) continue;
                    foreach (Match m in Identifier.Matches(VariableRef.Replace(value, " ")))
                        yield return m.Value;
                }
        }

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Tool(ToolCallEntry a) => ToolNameNormalizer.Normalize(a?.Tool)?.ToLowerInvariant();

        private static string Read(ToolCallEntry a, string key)
        {
            if (a?.Parameters == null || !a.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
    }
}
