using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Agrupa las acciones del plan por objeto y las ordena como hay que hacerlas en GeneXus:
    /// módulo, dominios, otros objetos, transacciones, grupos de subtipos, procedimientos y pantallas.
    /// Un atributo que el plan crea va con su transacción dueña (ActionTarget.AttributeOwnersInPlan).
    /// Función pura.
    /// </summary>
    public static class GuidedSectionPlanner
    {
        /// <summary>Secciones en orden de ejecución. Las acciones sin objeto van en la última sección.</summary>
        public static IList<GuidedSection> Plan(IList<ToolCallEntry> actions)
        {
            // Un grupo de subtipos va después de las transacciones que definen sus supertipos y antes de las que usan sus subtipos.
            var list = PhasePlanner.OrderGroupsBeforeUse((actions?.Where(a => a != null).ToList()) ?? new List<ToolCallEntry>());
            var owners = ActionTarget.AttributeOwnersInPlan(list);
            var byKey = new Dictionary<string, GuidedSection>(StringComparer.OrdinalIgnoreCase);
            var order = new List<GuidedSection>();

            foreach (var a in list)
            {
                var (type, name, rank) = TargetOf(a, owners);
                var key = (type ?? "") + "|" + (name ?? "");
                if (!byKey.TryGetValue(key, out var section))
                {
                    section = new GuidedSection { Rank = rank, Type = type, Name = name };
                    byKey[key] = section;
                    order.Add(section);
                }
                section.Actions.Add(a);
            }

            // Orden estable: primero por categoría, después por aparición en el plan.
            return order.Select((s, i) => (s, i)).OrderBy(x => x.s.Rank).ThenBy(x => x.i).Select(x => x.s).ToList();
        }

        // Objeto al que va la acción: (tipo SDK, nombre, rango de categoría).
        private static (string type, string name, int rank) TargetOf(ToolCallEntry a, IDictionary<string, string> owners)
        {
            var name = ActionTarget.NameOf(a);
            if (name == null) return (null, null, 9);

            var type = ActionTarget.SdkTypeName(ActionTarget.TypeOf(a) ?? "");
            if (string.Equals(type, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase))
            {
                // Propiedad de un atributo que el plan crea: va con su transacción.
                if (owners != null && owners.TryGetValue(name, out var owner) && owner != null)
                    return ("Transaction", owner, RankOf("Transaction"));
                return (type, name, RankOf(type));
            }
            return (type, name, RankOf(type));
        }

        private static int RankOf(string type)
        {
            switch ((type ?? "").ToLowerInvariant())
            {
                case "module": return 0;
                case "domain": return 1;
                case "transaction": return 3;
                case "group": return 3; // mismo rango que Transaction: el orden de aparición (PhasePlanner.OrderGroupsBeforeUse) decide
                case "procedure": return 5;
                case "webpanel":
                case "panel":
                case "webform": return 6;
                case "attribute": return 8;
                case "": return 7;
                case "sdt":
                case "dataprovider":
                case "table":
                case "index": return 2;
                default: return 7;
            }
        }
    }
}
