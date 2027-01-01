using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Decide si un plan necesita diff. El diff compara contra lo que ya había: un objeto que crea el mismo
    /// plan, o que GxBrain creó antes dentro del mismo pedido, no tiene un "antes" que el usuario deba revisar.
    /// Funciones puras; el estado del pedido vive en <see cref="CreatedObjectsRegistry"/>.
    /// </summary>
    public static class RequestCreationRules
    {
        /// <summary>Clave tipo|nombre de un objeto, con los alias de tipo unificados.</summary>
        public static string KeyOf(string objType, string objName)
            => NormalizeType(objType) + "|" + (objName ?? "");

        /// <summary>
        /// false solo si cada acción apunta a un objeto nuevo: creado por el mismo plan o presente en
        /// <paramref name="createdInRequest"/> (claves de <see cref="KeyOf"/>). Ante una acción sin objeto
        /// identificable, o un plan vacío, true.
        /// </summary>
        public static bool RequiresDiff(IEnumerable<ToolCallEntry> actions, IEnumerable<string> createdInRequest)
        {
            var list = actions?.Where(a => a != null).ToList();
            if (list == null || list.Count == 0) return true;

            var fresh = new HashSet<string>(createdInRequest ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            AddPlanCreations(list, fresh);
            return !list.All(a => Contains(fresh, ActionTarget.TypeOf(a), ActionTarget.NameOf(a)));
        }

        // Primero los objetos y después los atributos: un atributo agregado solo cuenta como nuevo si la
        // Transaction que lo recibe también lo es (en una existente puede ser un atributo que ya estaba).
        private static void AddPlanCreations(List<ToolCallEntry> actions, HashSet<string> fresh)
        {
            foreach (var a in actions)
            {
                // Subtipos (create_subtype_group, add_subtype): atributos nuevos, existan o no sus supertipos.
                foreach (var sub in ActionTarget.SubtypesCreatedBy(a)) fresh.Add(KeyOf(ActionTarget.AttributeType, sub));
                // restore_object vuelve a crear el objeto en la KB, igual que NamesCreatedByPlan.
                if (string.Equals(ToolNameNormalizer.Normalize(a.Tool), "restore_object", StringComparison.OrdinalIgnoreCase)
                    && ActionTarget.NameOf(a) is string restored)
                    fresh.Add(KeyOf(ActionTarget.TypeOf(a), restored));
                if (!ActionTarget.CreatesObject(a) || !(ActionTarget.NameOf(a) is string name)) continue;
                fresh.Add(KeyOf(ActionTarget.TypeOf(a), name));
                var key = ActionTarget.AutoKeyAttributeName(a);
                if (key != null) fresh.Add(KeyOf(ActionTarget.AttributeType, key));
            }
            foreach (var a in actions)
            {
                var added = ActionTarget.AddedAttributeName(a);
                if (added != null && Contains(fresh, ActionTarget.TypeOf(a), ActionTarget.NameOf(a)))
                    fresh.Add(KeyOf(ActionTarget.AttributeType, added));
            }
        }

        // El modelo omite a veces objectType: sin tipo se compara solo por nombre.
        private static bool Contains(HashSet<string> keys, string objType, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return false;
            if (!string.IsNullOrWhiteSpace(objType)) return keys.Contains(KeyOf(objType, objName));
            var suffix = "|" + objName;
            return keys.Any(k => k.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        }

        private static string NormalizeType(string objType)
        {
            return ActionTarget.SdkTypeName(objType);
        }
    }
}
