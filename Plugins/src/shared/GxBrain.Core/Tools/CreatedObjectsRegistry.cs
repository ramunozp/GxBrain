using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Objetos (tipo y nombre) que GxBrain creó con éxito durante el pedido en curso. Seguro entre hilos.
    /// Se vacía al empezar un plan de fases nuevo y al abortarlo.
    /// </summary>
    public sealed class CreatedObjectsRegistry
    {
        private readonly object _sync = new object();
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Clear()
        {
            lock (_sync) _keys.Clear();
        }

        /// <summary>true si el plan toca algo que existía antes del pedido (ver RequestCreationRules).</summary>
        public bool RequiresDiff(IEnumerable<ToolCallEntry> actions)
        {
            string[] snapshot;
            lock (_sync) snapshot = _keys.ToArray();
            return RequestCreationRules.RequiresDiff(actions, snapshot);
        }

        /// <summary>
        /// Registra una ejecución exitosa. <paramref name="results"/> es el dato de cada acción, en el mismo
        /// orden: un atributo se registra solo si la tool informa que lo creó (attributeCreated), porque
        /// add_transaction_attribute también reutiliza atributos que ya existían.
        /// </summary>
        public void Record(IList<ToolCallEntry> actions, IList<object> results)
        {
            if (actions == null) return;
            lock (_sync)
            {
                for (int i = 0; i < actions.Count; i++)
                {
                    var a = actions[i];
                    if (a == null) continue;
                    var result = results != null && i < results.Count ? results[i] : null;

                    // Lo que la tool informa haber creado (subtipos, objetos sin objectName): se registra aunque
                    // la acción no traiga objectName.
                    foreach (var key in CreatedKeysOf(a, result)) _keys.Add(key);

                    var name = ActionTarget.NameOf(a);
                    if (name == null) continue;
                    var type = ActionTarget.TypeOf(a);

                    if (ActionTarget.CreatesObject(a))
                    {
                        _keys.Add(RequestCreationRules.KeyOf(type, name));
                        var key = ActionTarget.AutoKeyAttributeName(a);
                        if (key != null) _keys.Add(RequestCreationRules.KeyOf(ActionTarget.AttributeType, key));
                        continue;
                    }

                    var tool = ToolNameNormalizer.Normalize(a.Tool);
                    if (string.Equals(tool, "delete_object", StringComparison.OrdinalIgnoreCase))
                        _keys.Remove(RequestCreationRules.KeyOf(type, name));
                    else if (string.Equals(tool, "rename_object", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_keys.Remove(RequestCreationRules.KeyOf(type, name))
                            && a.Parameters.TryGetValue("newObjectName", out var renamed) && renamed != null)
                            _keys.Add(RequestCreationRules.KeyOf(type, renamed.ToString()));
                    }
                    else if (ActionTarget.AddedAttributeName(a) is string added && WasAttributeCreated(result))
                        _keys.Add(RequestCreationRules.KeyOf(ActionTarget.AttributeType, added));
                }
            }
        }

        // Claves (tipo|nombre) que una ejecución exitosa creó según lo que informa la propia acción y su resultado.
        // Sin resultado que lo confirme, la tool no suma nada: un objeto que ya existía no es "creado".
        private static IEnumerable<string> CreatedKeysOf(ToolCallEntry a, object result)
        {
            var tool = ToolNameNormalizer.Normalize(a.Tool);
            foreach (var sub in ActionTarget.SubtypesCreatedBy(a))
                yield return RequestCreationRules.KeyOf(ActionTarget.AttributeType, sub);

            if (string.Equals(tool, "restore_object", StringComparison.OrdinalIgnoreCase) && ActionTarget.NameOf(a) is string restored)
                yield return RequestCreationRules.KeyOf(ActionTarget.TypeOf(a), restored);
            else if (string.Equals(tool, "create_datastore", StringComparison.OrdinalIgnoreCase)
                     && ParamOf(a, "name") is string ds && FlagOf(result, "created") == true)
                yield return RequestCreationRules.KeyOf("DataStore", ds);
            else if (string.Equals(tool, "create_design", StringComparison.OrdinalIgnoreCase)
                     && ParamOf(a, "name") is string dso && FlagOf(result, "updated") == false)
                yield return RequestCreationRules.KeyOf("DesignSystem", dso);
            else if (string.Equals(tool, "create_home", StringComparison.OrdinalIgnoreCase)
                     && ParamOf(a, "homeName") is string home && FlagOf(result, "created") == true)
                yield return RequestCreationRules.KeyOf("WebPanel", home);
        }

        private static string ParamOf(ToolCallEntry a, string key)
            => a.Parameters != null && a.Parameters.TryGetValue(key, out var v) && v != null && !string.IsNullOrWhiteSpace(v.ToString())
                ? v.ToString() : null;

        private static bool? FlagOf(object result, string key)
            => result != null && JToken.FromObject(result) is JObject data ? data.Value<bool?>(key) : null;

        private static bool WasAttributeCreated(object result) => FlagOf(result, "attributeCreated") == true;
    }
}
