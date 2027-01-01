using System;
using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Sentinel.Execution
{
    // Índices (table_manage_index) en el DryRun — ver ValidateStrong en DryRunEngine.cs.
    // El nombre del índice no lleva el prefijo temporal, así que ejecutarlo de verdad tocaba la KB real al
    // VALIDAR: 'create' dejaba un índice suelto por cada validación y 'drop' borraba el índice real.
    public partial class DryRunEngine
    {
        // Cambios de índices que el plan ya hizo antes de la acción actual (como solo se validan, la KB no
        // los refleja).
        private sealed class PlannedIndexChanges
        {
            public readonly HashSet<string> Created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Dropped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Parámetros con los que validar la acción sin escribir (validateOnly). Devuelve null si no hay nada
        /// que preguntarle a la tool: con 'error' si el plan es incoherente, sin él si la acción es correcta.
        /// </summary>
        private static Dictionary<string, object> BuildIndexValidationParams(ToolCallEntry action,
            Dictionary<string, object> remapped, bool isModification, PlannedIndexChanges planned, out string error)
        {
            error = null;
            var operation = GetParam(action, "action")?.Trim().ToLowerInvariant();
            var name = GetParam(action, "indexName")?.Trim() ?? "";

            if (operation == "create")
            {
                if (name.Length > 0 && !planned.Created.Add(name))
                {
                    error = $"El plan crea dos veces el índice '{name}'.";
                    return null;
                }
                var pars = new Dictionary<string, object>(remapped) { ["validateOnly"] = true };
                // El plan lo borra antes de volver a crearlo: el nombre quedará libre al aplicar.
                if (planned.Dropped.Remove(name)) pars["replacesDropped"] = true;
                return pars;
            }

            if (operation == "drop")
            {
                if (planned.Created.Remove(name)) return null; // borra un índice que este mismo plan crea
                if (name.Length > 0 && !planned.Dropped.Add(name))
                {
                    error = $"El plan borra dos veces el índice '{name}'.";
                    return null;
                }
                // El temporal no tiene los índices del objeto: se comprueba contra el objeto real.
                return new Dictionary<string, object>(isModification ? action.Parameters : remapped) { ["validateOnly"] = true };
            }

            return remapped; // list: solo lectura
        }
    }
}
