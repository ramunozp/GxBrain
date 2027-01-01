using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Operación inversa de table_manage_index: create → drop, drop → create con la definición leída antes de
    /// borrar. Se arma ANTES de ejecutar la acción.
    /// </summary>
    internal static class IndexUndoBuilder
    {
        private const string ToolName = "table_manage_index";
        private static readonly GxLogger Log = GxLogger.For(typeof(IndexUndoBuilder));

        public static RollbackEntry Build(ToolCallEntry action, IGxToolsWrapper tools, SessionContext session)
        {
            switch (Read(action, "action")?.Trim().ToLowerInvariant())
            {
                case "create": return UndoCreate(action, tools, session);
                case "drop":   return UndoDrop(action, tools, session);
                default:       return null; // list no cambia nada
            }
        }

        // Solo se registra si la tool confirma que el índice se puede crear: si ya existe, la acción va a
        // fallar sin crear nada y el deshacer borraría el índice preexistente.
        private static RollbackEntry UndoCreate(ToolCallEntry action, IGxToolsWrapper tools, SessionContext session)
        {
            var check = new Dictionary<string, object>(action.Parameters) { ["validateOnly"] = true };
            var pre = tools.Invoke(ToolName, check, session);
            if (!pre.Success)
            {
                Log.Info($"[Rollback] {ToolName} create: sin deshacer registrado ({pre.Error}).");
                return null;
            }
            var undo = TargetOf(action, "drop");
            undo["indexName"] = Read(action, "indexName");
            return Entry(action, "create", undo);
        }

        private static RollbackEntry UndoDrop(ToolCallEntry action, IGxToolsWrapper tools, SessionContext session)
        {
            var name = Read(action, "indexName")?.Trim();
            var list = tools.Invoke(ToolName, TargetOf(action, "list"), session);
            var index = list.Success && list.Data != null
                ? (JObject.FromObject(list.Data)["indexes"] as JArray)?
                    .FirstOrDefault(i => string.Equals((string)i["name"], name, StringComparison.OrdinalIgnoreCase))
                : null;
            if (index == null)
            {
                Log.Info($"[Rollback] {ToolName} drop: '{name}' no está en la tabla, sin deshacer registrado. {list.Error}");
                return null;
            }
            if ((index["descending"] as JArray)?.Count > 0)
            {
                Log.Warn($"[Rollback] {ToolName} drop: '{name}' tiene columnas descendentes, que la tool no sabe crear. Rollback no disponible.");
                return null;
            }

            var undo = TargetOf(action, "create");
            undo["indexName"] = name;
            undo["columns"]   = string.Join(",", (index["members"] as JArray ?? new JArray()).Select(m => (string)m));
            undo["isUnique"]  = string.Equals((string)index["indexType"], "Unique", StringComparison.OrdinalIgnoreCase);
            return Entry(action, "drop", undo);
        }

        private static Dictionary<string, object> TargetOf(ToolCallEntry action, string operation)
        {
            var p = new Dictionary<string, object> { { "action", operation } };
            foreach (var key in new[] { "objectName", "objectType", "levelIndex" })
                if (action.Parameters.TryGetValue(key, out var v) && v != null) p[key] = v;
            return p;
        }

        private static RollbackEntry Entry(ToolCallEntry action, string operation, Dictionary<string, object> undo)
            => new RollbackEntry
            {
                Tool        = ToolName,
                Description = $"undo {ToolName} {operation} {Read(action, "indexName")} in {Read(action, "objectName")}",
                Parameters  = undo
            };

        private static string Read(ToolCallEntry action, string key)
            => action.Parameters != null && action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
    }
}
