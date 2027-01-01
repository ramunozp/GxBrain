using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>Resultado de un lote: el dato de cada acción, igual al que daría ejecutada sola.</summary>
    public sealed class TransactionBatchResult
    {
        public List<object> Results { get; set; }
    }

    /// <summary>
    /// Qué acciones consecutivas de un plan arman la misma Transaction y pueden hacerse con un solo Save:
    /// create_object de la Transaction, add_transaction_attribute (de cualquier nivel),
    /// add_transaction_level y la propiedad Business Component seguidos sobre la misma, y a continuación sus
    /// reglas y eventos (add_rule, add_event, set_part_content de Rules/Events). Nunca se reordena: el resto
    /// (incluidas las fórmulas, que son del atributo) corta el lote y va una por una.
    /// </summary>
    public static class TransactionBatch
    {
        private const string TransactionType = "Transaction";

        /// <summary>Cantidad de acciones agrupables desde 'start' (1 = no hay nada que agrupar).</summary>
        public static int Length(IList<ToolCallEntry> actions, int start)
        {
            var head = actions[start];
            var name = Read(head, "objectName");
            var attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (name == null) return 1;
            if (IsNewTransaction(head)) { }
            else if (AddedAttribute(head) is string first) attributes.Add(first);
            else return 1;

            int end = start + 1;
            // Un atributo repetido corta el lote: su deshacer depende de lo que haya dejado el anterior.
            // Reglas y eventos solo al final del lote: un atributo o nivel posterior lo corta, para que el orden
            // de deshacer no saque un atributo que una regla todavía usa.
            bool tail = false;
            for (; end < actions.Count && IsOn(actions[end], name); end++)
            {
                if (IsBusinessComponent(actions[end])) continue;
                if (IsRuleOrEvent(actions[end])) { tail = true; continue; }
                var added = AddedAttribute(actions[end]);
                if (tail || added == null || !attributes.Add(added)) break;
            }
            return end - start;
        }

        /// <summary>Ejecuta el lote con la tool interna. Sin ella, devuelve un fallo.</summary>
        public static ToolResult Invoke(IGxToolsWrapper tools, IList<ToolCallEntry> actions, int start, int count,
            SessionContext session)
        {
            if (tools.GetTool(InternalToolNames.BuildTransaction) == null)
                return ToolResult.Fail("Guardado conjunto no disponible.");
            return tools.Invoke(InternalToolNames.BuildTransaction, new Dictionary<string, object>
            {
                { "objectName", Read(actions[start], "objectName") },
                { "actions", actions.Skip(start).Take(count).ToList() }
            }, session);
        }

        private static bool IsNewTransaction(ToolCallEntry action)
            => Is(action, "create_object")
               && string.Equals(Read(action, "objectType"), TransactionType, StringComparison.OrdinalIgnoreCase)
               && !string.Equals(Read(action, "temporary"), bool.TrueString, StringComparison.OrdinalIgnoreCase);

        // Atributo que la acción agrega a la estructura (la clave, si crea un nivel), o null.
        private static string AddedAttribute(ToolCallEntry action)
        {
            if (!string.Equals(Read(action, "objectType"), TransactionType, StringComparison.OrdinalIgnoreCase))
                return null;
            if (Is(action, "add_transaction_attribute")) return Read(action, "attributeName");
            return Is(action, "add_transaction_level") && Read(action, "levelName") != null
                ? Read(action, "keyAttributeName")
                : null;
        }

        private static bool IsBusinessComponent(ToolCallEntry action)
        {
            var property = Read(action, "propertyName");
            return Is(action, "update_object_property")
                   && string.Equals(Read(action, "objectType"), TransactionType, StringComparison.OrdinalIgnoreCase)
                   && (string.Equals(property, "BusinessComponent", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(property, "idISBUSINESSCOMPONENT", StringComparison.OrdinalIgnoreCase))
                   && bool.TryParse(Read(action, "propertyValue"), out _);
        }

        private static bool IsOn(ToolCallEntry action, string name)
            => string.Equals(Read(action, "objectName"), name, StringComparison.OrdinalIgnoreCase);

        // Sin objectType vale: el nombre es el de la Transaction del lote.
        private static bool IsRuleOrEvent(ToolCallEntry action)
        {
            var type = Read(action, "objectType");
            if (type != null && !string.Equals(type, TransactionType, StringComparison.OrdinalIgnoreCase))
                return false;
            if (Is(action, "add_rule") || Is(action, "add_event")) return true;
            var part = Read(action, "partName");
            return Is(action, "set_part_content") && (part == "RulesPart" || part == "EventsPart");
        }

        private static bool Is(ToolCallEntry action, string tool)
            => string.Equals(ToolNameNormalizer.Normalize(action?.Tool), tool, StringComparison.OrdinalIgnoreCase);

        private static string Read(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
    }
}
