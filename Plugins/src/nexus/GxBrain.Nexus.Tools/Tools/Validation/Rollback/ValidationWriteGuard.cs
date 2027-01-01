using System;
using System.Collections;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Dentro de la transacción nada puede escribir fuera de ella: la papelera (tabla y .xpz) no se deshace.
    /// </summary>
    public static class ValidationWriteGuard
    {
        private const string Skip = "skipRecycleBin";

        /// <summary>Ajusta los parámetros de la tool; devuelve el motivo si no se puede ejecutar.</summary>
        public static string Apply(string tool, Dictionary<string, object> parameters)
        {
            var name = ToolNameNormalizer.Normalize(tool);
            if (name == "restore_object" || name == "empty_recycle_bin")
                return $"'{name}' escribe en la papelera: no se ejecuta dentro de la transacción.";
            if (parameters == null) return null;
            if (name == "delete_object") parameters[Skip] = true;
            else if (name == InternalToolNames.DeleteObjects && parameters.TryGetValue("actions", out var raw) && raw is IEnumerable list)
            {
                foreach (var item in list)
                    if (item is ToolCallEntry action)
                    {
                        if (action.Parameters == null) action.Parameters = new Dictionary<string, object>();
                        action.Parameters[Skip] = true;
                    }
            }
            return null;
        }
    }
}
