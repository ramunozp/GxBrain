using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Grupos del plan que SOLO borran (delete_object): no hay nada que simular en un temporal. El DryRun
    // armaba igual un temporal con create_object, que falla para tipos que no se crean así (Index,
    // Attribute, ...): "Tipo desconocido: 'Index'", y un borrado válido quedaba rechazado. Se valida sin
    // temporal: el objeto tiene que existir en la KB.
    public partial class DryRunEngine
    {
        private void ValidateDeleteOnlyGroups(Dictionary<string, List<ToolCallEntry>> groupActions,
            Dictionary<string, string> groupTypes, DryRunResult result, SessionContext session)
        {
            foreach (var objName in groupActions.Keys.ToList())
            {
                var groupList = groupActions[objName];
                if (groupList.Count == 0 || !groupList.All(a =>
                        string.Equals(ToolNameNormalizer.Normalize(a?.Tool), "delete_object", StringComparison.OrdinalIgnoreCase)))
                    continue;

                int errorsBefore = result.Errores.Count;
                groupTypes.TryGetValue(objName, out var declaredType);
                var resolved = ResolveExistingObjectType(objName, session);
                bool exists = !string.IsNullOrWhiteSpace(resolved)
                    || (string.Equals(declaredType, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase) && AttributeExists(objName, session));
                if (!exists)
                    result.Errores.Add($"{declaredType ?? "Objeto"}:{objName}: no existe en la KB, no hay nada que borrar.");

                result.GroupActionsHash[objName] = ComputeGroupHash(groupList);
                result.GroupErrors[objName] = result.Errores.Skip(errorsBefore).ToList();
                groupActions.Remove(objName);
                groupTypes.Remove(objName);
                Log.Info($"[DryRun] '{objName}' solo se borra: validado sin temporal ({result.Errores.Count - errorsBefore} error(es)).");
            }
        }
    }
}
