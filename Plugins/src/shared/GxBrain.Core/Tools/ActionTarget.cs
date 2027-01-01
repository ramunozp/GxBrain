using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Objeto de la KB al que apunta una acción de un plan. Casi todas las tools usan 'objectName'; las de
    /// SubType Group usan 'groupName'. Leer solo 'objectName' las dejaba sin objeto: el filtro de fases las
    /// descartaba y la fase nunca avanzaba. Todo código que agrupe, filtre o compare acciones por objeto
    /// debe usar esta clase.
    /// </summary>
    public static class ActionTarget
    {
        // Nombre del tipo en el descriptor del SDK (no "SubTypeGroup").
        public const string SubtypeGroupType = "Group";

        /// <summary>
        /// Tipo de una acción llevado al nombre del descriptor del SDK, para compararlo con
        /// KBObject.TypeDescriptor.Name ("SubTypeGroup" → "Group", "BC" → "Transaction"). Sin esto, un grupo
        /// nunca coincidía y los chequeos contra la KB lo daban por inexistente.
        /// </summary>
        public static string SdkTypeName(string objType)
        {
            var t = (objType ?? "").Replace(" ", "").Trim();
            if (t.Equals("BC", StringComparison.OrdinalIgnoreCase)) return "Transaction";
            if (t.Equals("SubTypeGroup", StringComparison.OrdinalIgnoreCase)) return SubtypeGroupType;
            return t;
        }

        /// <summary>true si el tipo del descriptor del SDK corresponde al tipo de la acción (vacío = cualquiera).</summary>
        public static bool SameSdkType(string sdkTypeName, string objType)
            => string.IsNullOrWhiteSpace(objType)
               || string.Equals(sdkTypeName, SdkTypeName(objType), StringComparison.OrdinalIgnoreCase);

        /// <summary>Nombre del objeto de la acción, o null si no tiene.</summary>
        public static string NameOf(ToolCallEntry action)
            => Read(action, "objectName") ?? Read(action, "groupName");

        /// <summary>Tipo del objeto de la acción, o null si la acción no lo trae.</summary>
        public static string TypeOf(ToolCallEntry action)
            => Read(action, "objectType")
               ?? (Read(action, "objectName") == null && Read(action, "groupName") != null ? SubtypeGroupType : null);

        /// <summary>true si la acción crea el objeto que nombra (create_object, create_subtype_group).</summary>
        public static bool CreatesObject(ToolCallEntry action)
        {
            var tool = ToolNameNormalizer.Normalize(action?.Tool);
            return string.Equals(tool, "create_object", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Tipo del descriptor del SDK para un atributo.</summary>
        public const string AttributeType = "Attribute";

        /// <summary>
        /// Nombres que el plan hace existir: objetos creados o restaurados, la clave "{Nombre}Id" que GeneXus
        /// crea sola con una Transaction/BC nueva, y los atributos que agregan add_transaction_attribute y
        /// add_transaction_level. Una acción posterior sobre uno de esos nombres no apunta a algo faltante.
        /// </summary>
        public static HashSet<string> NamesCreatedByPlan(IEnumerable<ToolCallEntry> actions)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (actions == null) return names;
            foreach (var a in actions)
            {
                if (a == null) continue;
                bool creates = CreatesObject(a);
                if ((creates || string.Equals(ToolNameNormalizer.Normalize(a.Tool), "restore_object", StringComparison.OrdinalIgnoreCase))
                    && NameOf(a) is string cn)
                {
                    names.Add(cn);
                    var key = AutoKeyAttributeName(a);
                    if (key != null) names.Add(key);
                }
                var added = AddedAttributeName(a);
                if (added != null) names.Add(added);
            }
            return names;
        }

        /// <summary>
        /// Clave "{Nombre}Id" que GeneXus crea sola al crear una Transaction/BC (ver CreateObjectTool), o null
        /// si la acción no crea una Transaction/BC.
        /// </summary>
        public static string AutoKeyAttributeName(ToolCallEntry action)
        {
            if (!string.Equals(ToolNameNormalizer.Normalize(action?.Tool), "create_object", StringComparison.OrdinalIgnoreCase))
                return null;
            var type = TypeOf(action);
            if (!string.Equals(type, "Transaction", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(type, "BC", StringComparison.OrdinalIgnoreCase))
                return null;
            var name = Read(action, "objectName");
            return name == null ? null : name + "Id";
        }

        /// <summary>
        /// Atributo que la acción agrega a una Transaction (add_transaction_attribute) o la clave de un nivel
        /// nuevo (add_transaction_level). Null si la acción no agrega un atributo.
        /// </summary>
        public static string AddedAttributeName(ToolCallEntry action)
        {
            var tool = ToolNameNormalizer.Normalize(action?.Tool);
            if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase))
                return Read(action, "attributeName");
            if (string.Equals(tool, "add_transaction_level", StringComparison.OrdinalIgnoreCase))
                return Read(action, "keyAttributeName");
            return null;
        }

        /// <summary>
        /// Subtipos que la acción crea: los de create_subtype_group ("Subtipo:Supertipo, ...") y el de add_subtype.
        /// Cada subtipo es un atributo nuevo. Vacío si la acción no crea subtipos.
        /// </summary>
        public static IEnumerable<string> SubtypesCreatedBy(ToolCallEntry action)
        {
            var tool = ToolNameNormalizer.Normalize(action?.Tool);
            if (string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var spec in (Read(action, "subtypes") ?? "").Split(','))
                {
                    var colon = spec.IndexOf(':');
                    var sub = (colon > 0 ? spec.Substring(0, colon) : spec).Trim();
                    if (sub.Length > 0) yield return sub;
                }
            }
            else if (string.Equals(tool, "add_subtype", StringComparison.OrdinalIgnoreCase)
                     && Read(action, "subtypeName") is string s)
                yield return s.Trim();
        }

        /// <summary>Atributo en el que se basa lo que la acción define (basedOnAttribute), o null.</summary>
        public static string BasedOnAttributeName(ToolCallEntry action) => Read(action, "basedOnAttribute");

        /// <summary>Dominios y SDT en los que se basa lo que la acción define.</summary>
        public static IEnumerable<string> BasedOnTypeNames(ToolCallEntry action)
            => new[] { "basedOnDomain", "basedOnSdt", "sdtName" }.Select(k => Read(action, k)).Where(v => v != null);

        /// <summary>
        /// Transacción dueña de cada atributo que el plan crea: la clave "{Nombre}Id" de una Transaction/BC
        /// nueva, o la primera transacción que agrega el atributo (add_transaction_attribute/level). Una acción
        /// sobre ese atributo (por ejemplo, ponerle Autonumber) es parte del trabajo de su transacción, no un
        /// objeto aparte.
        /// </summary>
        public static Dictionary<string, string> AttributeOwnersInPlan(IEnumerable<ToolCallEntry> actions)
        {
            var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (actions == null) return owners;
            foreach (var a in actions)
            {
                if (a == null) continue;
                var key = AutoKeyAttributeName(a);
                if (key != null && !owners.ContainsKey(key)) owners[key] = Read(a, "objectName");
                var added = AddedAttributeName(a);
                if (added != null && !owners.ContainsKey(added) && NameOf(a) is string trn) owners[added] = trn;
            }
            return owners;
        }

        /// <summary>
        /// Objeto al que pertenece la acción para agrupar en fases: la transacción dueña si la acción apunta a
        /// un atributo que el plan crea (ver AttributeOwnersInPlan); si no, NameOf.
        /// </summary>
        public static string PhaseObjectOf(ToolCallEntry action, IDictionary<string, string> owners)
        {
            var name = NameOf(action);
            if (name != null && owners != null
                && string.Equals(TypeOf(action), AttributeType, StringComparison.OrdinalIgnoreCase)
                && owners.TryGetValue(name, out var owner) && owner != null)
                return owner;
            return name;
        }

        /// <summary>
        /// Transacciones del plan que usan los subtipos de cada SubType Group que el plan crea o amplía
        /// (create_subtype_group "Subtipo:Supertipo, ..." o add_subtype). Un grupo es trabajo previo de esas
        /// transacciones: si la fase las incluye pero no nombra el grupo, el grupo igual pertenece a la fase.
        /// </summary>
        public static Dictionary<string, HashSet<string>> SubtypeGroupUsersInPlan(IEnumerable<ToolCallEntry> actions)
        {
            var users = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            if (actions == null) return users;
            var list = actions.Where(a => a != null).ToList();
            var groupOfSubtype = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in list)
            {
                var tool = ToolNameNormalizer.Normalize(a.Tool);
                var group = Read(a, "groupName");
                if (group == null) continue;
                if (string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var spec in (Read(a, "subtypes") ?? "").Split(','))
                    {
                        var colon = spec.IndexOf(':');
                        var sub = (colon > 0 ? spec.Substring(0, colon) : spec).Trim();
                        if (sub.Length > 0) groupOfSubtype[sub] = group;
                    }
                }
                else if (string.Equals(tool, "add_subtype", StringComparison.OrdinalIgnoreCase)
                         && Read(a, "subtypeName") is string s)
                    groupOfSubtype[s.Trim()] = group;
            }
            foreach (var a in list)
            {
                var added = AddedAttributeName(a);
                if (added == null || !groupOfSubtype.TryGetValue(added, out var g) || NameOf(a) is not string trn) continue;
                if (!users.TryGetValue(g, out var set)) users[g] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(trn);
            }
            return users;
        }

        /// <summary>
        /// Nombres de fase a los que pertenece la acción: PhaseObjectOf y, si apunta a un SubType Group, las
        /// transacciones que usan sus subtipos (ver SubtypeGroupUsersInPlan).
        /// </summary>
        public static IEnumerable<string> PhaseObjectsOf(ToolCallEntry action, IDictionary<string, string> owners,
            IDictionary<string, HashSet<string>> groupUsers)
        {
            var name = PhaseObjectOf(action, owners);
            if (name == null) yield break;
            yield return name;
            if (groupUsers != null && string.Equals(TypeOf(action), SubtypeGroupType, StringComparison.OrdinalIgnoreCase)
                && groupUsers.TryGetValue(name, out var trns))
                foreach (var t in trns) yield return t;
        }

        private static string Read(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
    }
}
