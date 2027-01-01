using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Deshacer de los atributos que crea un plan. Borrar una Transaction no borra sus atributos: quedaban
    /// sueltos en la KB tras un rollback o abort_phases. Se registran, ANTES de ejecutar la acción:
    /// - create_object de Transaction/BC: borrar la clave "{Nombre}Id" que GeneXus crea sola.
    /// - add_transaction_attribute / add_transaction_level: borrar el atributo nuevo y, si la Transaction ya
    ///   existía, sacarlo antes de su estructura (o quitar el nivel nuevo).
    /// En una Transaction que ya existía, un atributo global preexistente que no estaba en ella también se
    /// saca de su estructura (sin borrarlo).
    /// Solo se borra un atributo que no existía antes del plan: uno preexistente nunca se toca. Los borrados
    /// son Deferred (ver RollbackEntry): corren al final, cuando ninguna Transaction del plan los usa.
    /// Una instancia por ejecución de plan: recuerda los atributos que el plan ya creó.
    /// </summary>
    internal sealed class AttributeUndoBuilder
    {
        private static readonly GxLogger Log = GxLogger.For<AttributeUndoBuilder>();

        private readonly IGxToolsWrapper _tools;
        private readonly SessionContext _session;
        private readonly HashSet<string> _createdByPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public AttributeUndoBuilder(IGxToolsWrapper tools, SessionContext session)
        {
            _tools = tools;
            _session = session;
        }

        /// <summary>Copia independiente, con los atributos que el plan ya creó.</summary>
        public AttributeUndoBuilder Fork()
        {
            var copy = new AttributeUndoBuilder(_tools, _session);
            copy._createdByPlan.UnionWith(_createdByPlan);
            return copy;
        }

        /// <param name="freshObject">true si la Transaction de la acción la crea este mismo plan.</param>
        public List<RollbackEntry> Build(ToolCallEntry action, bool freshObject)
        {
            var entries = new List<RollbackEntry>();
            if (action?.Parameters == null) return entries;

            var keyAttr = ActionTarget.AutoKeyAttributeName(action);
            if (keyAttr != null)
            {
                if (IsNewAttribute(keyAttr)) entries.Add(DeleteAttribute(keyAttr, "clave de " + ActionTarget.NameOf(action)));
                return entries;
            }

            var added = ActionTarget.AddedAttributeName(action);
            if (added == null) return entries;
            bool isLevel = string.Equals(ToolNameNormalizer.Normalize(action.Tool), "add_transaction_level", StringComparison.OrdinalIgnoreCase);

            // Un atributo que el plan ya creó en una acción anterior también es "del plan".
            bool createdEarlier = _createdByPlan.Contains(added);
            bool isNew = createdEarlier || IsNewAttribute(added);
            if (isNew && !createdEarlier) entries.Add(DeleteAttribute(added, "agregado a " + ActionTarget.NameOf(action)));

            // Nivel nuevo en una Transaction que ya existía: se quita (con su clave adentro).
            if (!freshObject && isLevel) AddLevelUndo(action, entries);

            // Transaction que ya existía: hay que sacar el atributo de su estructura antes de borrarlo. Si
            // la crea el plan, no hace falta: se borra entera antes que los atributos.
            // Un atributo que ya existía como global solo se saca si no estaba antes en esta Transaction.
            if (!freshObject && string.Equals(ToolNameNormalizer.Normalize(action.Tool), "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                && (isNew || IsAbsentFromTransaction(action, added)))
            {
                entries.Add(new RollbackEntry
                {
                    Tool = "remove_transaction_attribute",
                    Description = $"undo add_transaction_attribute {ActionTarget.NameOf(action)}.{added}",
                    Parameters = new Dictionary<string, object>
                    {
                        { "objectName", ActionTarget.NameOf(action) },
                        { "objectType", ActionTarget.TypeOf(action) ?? "Transaction" },
                        { "attributeName", added }
                    }
                });
            }
            return entries;
        }

        // El deshacer solo se registra si el nivel no existía: si ya estaba, la acción falla y no se toca.
        private void AddLevelUndo(ToolCallEntry action, List<RollbackEntry> entries)
        {
            try
            {
                var check = new Dictionary<string, object>(action.Parameters) { ["checkOnly"] = true };
                var r = _tools.Invoke("add_transaction_level", check, _session);
                var present = r?.Success == true && r.Data != null ? JObject.FromObject(r.Data).Value<bool?>("present") : null;
                if (present == false)
                {
                    var undo = new Dictionary<string, object>(action.Parameters) { ["rollback"] = true };
                    entries.Add(new RollbackEntry
                    {
                        Tool = "add_transaction_level",
                        Description = $"undo add_transaction_level {ActionTarget.NameOf(action)}",
                        Parameters = undo
                    });
                    return;
                }
                if (present == true) return;
                Log.Warn($"[Rollback] No se pudo comprobar el nivel de '{ActionTarget.NameOf(action)}' ({r?.Error}): sin deshacer.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[Rollback] No se pudo comprobar el nivel de '{ActionTarget.NameOf(action)}': {ex.Message}. Sin deshacer.");
            }
            entries.Add(ExecutionEngine.IrreversibleEntry(action));
        }

        // true solo si se comprobó que la Transaction no tiene el atributo. Ante la duda, false: es
        // preferible dejarlo que sacar uno que ya estaba.
        private bool IsAbsentFromTransaction(ToolCallEntry action, string attribute)
        {
            var transaction = ActionTarget.NameOf(action);
            try
            {
                var r = _tools.Invoke("remove_transaction_attribute", new Dictionary<string, object>
                {
                    { "objectName", transaction },
                    { "objectType", ActionTarget.TypeOf(action) ?? "Transaction" },
                    { "attributeName", attribute },
                    { "checkOnly", true }
                }, _session);
                if (r?.Success != true || r.Data == null)
                {
                    Log.Warn($"[Rollback] No se pudo comprobar si '{transaction}' tiene '{attribute}' ({r?.Error}): sin deshacer.");
                    return false;
                }
                return JObject.FromObject(r.Data).Value<bool?>("present") == false;
            }
            catch (Exception ex)
            {
                Log.Warn($"[Rollback] No se pudo comprobar si '{transaction}' tiene '{attribute}': {ex.Message}. Sin deshacer.");
                return false;
            }
        }

        // true si el atributo no existe hoy en la KB (lo va a crear la acción). Ante la duda (no se pudo
        // consultar) devuelve false: es preferible dejar un atributo suelto que borrar uno del usuario.
        private bool IsNewAttribute(string name)
        {
            if (_createdByPlan.Contains(name)) return false;
            try
            {
                var r = _tools.Invoke("check_object_exists", new Dictionary<string, object>
                {
                    { "objectName", name },
                    { "objectType", ActionTarget.AttributeType }
                }, _session);
                if (r?.Success != true || r.Data == null)
                {
                    Log.Warn($"[Rollback] No se pudo comprobar si el atributo '{name}' existe ({r?.Error}): sin deshacer.");
                    return false;
                }
                bool exists = JObject.FromObject(r.Data).Value<bool?>("exists") == true;
                if (!exists) _createdByPlan.Add(name);
                return !exists;
            }
            catch (Exception ex)
            {
                Log.Warn($"[Rollback] No se pudo comprobar si el atributo '{name}' existe: {ex.Message}. Sin deshacer.");
                return false;
            }
        }

        private static RollbackEntry DeleteAttribute(string name, string reason) => new RollbackEntry
        {
            Tool = "delete_object",
            Description = $"undo atributo {name} ({reason})",
            Deferred = true,
            Parameters = new Dictionary<string, object>
            {
                { "objectName", name },
                { "objectType", ActionTarget.AttributeType },
                { "confirm", true },
                { "skipRecycleBin", true }
            }
        };
    }
}
