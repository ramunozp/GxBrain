using System;
using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Objetos y atributos que tocan las acciones de un plan, para contarlos y nombrarlos aparte. Es el único
    /// lugar que decide si una acción apunta a un atributo. Un mismo nombre puede estar en los dos grupos.
    /// </summary>
    public sealed class TouchedTargets
    {
        private readonly Dictionary<ToolCallEntry, string> _types = new Dictionary<ToolCallEntry, string>();
        private readonly HashSet<string> _planAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _objects = new List<string>();
        private readonly List<string> _attributes = new List<string>();

        /// <param name="plan">
        /// Plan entero, antes de agrupar por objeto: la agrupación reescribe objectType por nombre y aquí se
        /// guarda el que traía cada acción.
        /// </param>
        public TouchedTargets(IEnumerable<ToolCallEntry> plan = null)
        {
            if (plan == null) return;
            var actions = new List<ToolCallEntry>(plan);
            _planAttributes.UnionWith(ActionTarget.AttributeOwnersInPlan(actions).Keys);
            foreach (var a in actions)
            {
                if (a == null) continue;
                var type = ActionTarget.TypeOf(a);
                if (type != null) _types[a] = type;
                if (ActionTarget.CreatesObject(a) && ActionTarget.NameOf(a) is string created) _planAttributes.Remove(created);
            }
        }

        public IList<string> Objects => _objects;
        public IList<string> Attributes => _attributes;

        /// <summary>Objetos y atributos de unas acciones.</summary>
        public static TouchedTargets Of(IEnumerable<ToolCallEntry> actions)
        {
            var targets = new TouchedTargets(actions);
            foreach (var a in actions ?? new ToolCallEntry[0]) targets.Add(a);
            return targets;
        }

        /// <summary>
        /// true si (tipo, nombre) es un atributo: tipo Attribute o, sin tipo, un atributo que el plan agrega.
        /// </summary>
        public bool IsAttribute(string type, string name)
            => string.IsNullOrWhiteSpace(type)
                ? name != null && _planAttributes.Contains(name)
                : string.Equals(type.Trim(), ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase);

        public void Add(ToolCallEntry action)
        {
            var name = ActionTarget.NameOf(action);
            if (name == null) return;
            if (!_types.TryGetValue(action, out var type)) type = ActionTarget.TypeOf(action);
            if (IsAttribute(type, name)) Add(_attributes, _seenAttributes, name);
            else AddObject(name);
        }

        public void AddObject(string name) => Add(_objects, _seenObjects, name);

        private static void Add(List<string> list, HashSet<string> seen, string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(name)) list.Add(name);
        }
    }
}
