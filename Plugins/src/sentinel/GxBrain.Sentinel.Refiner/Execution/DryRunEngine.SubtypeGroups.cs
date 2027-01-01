using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Grupos del plan cuyo objeto es un SubType Group (objectType "Group") sin create_object: por ejemplo,
    // move_object_to_folder de un grupo que el mismo plan crea con create_subtype_group. El DryRun armaba un
    // temporal con create_object, que rechaza los SubType Group ("se crea con create_subtype_group") y el plan
    // válido quedaba rechazado. Se validan sin temporal: el grupo tiene que existir o crearlo el plan.
    public partial class DryRunEngine
    {
        private void ValidateSubtypeGroupGroups(List<ToolCallEntry> allActions,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            DryRunResult result, SessionContext session)
        {
            var createdGroups = new HashSet<string>(
                (allActions ?? new List<ToolCallEntry>())
                    .Where(a => string.Equals(ToolNameNormalizer.Normalize(a?.Tool), "create_subtype_group", StringComparison.OrdinalIgnoreCase))
                    .Select(ActionTarget.NameOf)
                    .Where(n => n != null),
                StringComparer.OrdinalIgnoreCase);

            foreach (var objName in groupActions.Keys.ToList())
            {
                groupTypes.TryGetValue(objName, out var declaredType);
                if (!string.Equals(declaredType, ActionTarget.SubtypeGroupType, StringComparison.OrdinalIgnoreCase)) continue;
                var groupList = groupActions[objName];
                if (groupList.Any(ActionTarget.CreatesObject)) continue;

                int errorsBefore = result.Errores.Count;
                bool exists = createdGroups.Contains(objName)
                    || string.Equals(ResolveExistingObjectType(objName, session), ActionTarget.SubtypeGroupType, StringComparison.OrdinalIgnoreCase);
                if (!exists)
                    result.Errores.Add($"{ActionTarget.SubtypeGroupType}:{objName}: el SubType Group no existe en la KB y el plan no lo crea (create_subtype_group).");
                else
                    result.Errores.AddRange(Validate(session, groupList).Errores);

                result.GroupActionsHash[objName] = ComputeGroupHash(groupList);
                result.GroupErrors[objName] = result.Errores.Skip(errorsBefore).ToList();
                groupActions.Remove(objName);
                groupTypes.Remove(objName);
                Log.Info($"[DryRun] '{objName}' es un SubType Group: validado sin temporal ({result.Errores.Count - errorsBefore} error(es)).");
            }
        }
    }
}
