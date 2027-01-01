using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Grupos del plan cuyo objeto es un ATRIBUTO (ej. update_object_property sobre la clave "{Trn}Id" para
    // cambiar Length o AUTONUMBER). El DryRun valida cada objeto en un temporal creado con create_object,
    // pero los atributos no se crean así: el temporal fallaba con "Tipo desconocido: 'Attribute'" y el plan
    // se rechazaba. Estos grupos se validan sin temporal: el atributo tiene que existir en la KB o crearlo el
    // mismo plan, y cada acción pasa la validación barata. Se sacan de 'groupActions' para que el resto del
    // DryRun (temporales, renombres) no los toque.
    public partial class DryRunEngine
    {
        // Devuelve los grupos de atributos que crea (o menciona) el plan: se prueban con temporales, ver
        // DryRunEngine.PlannedAttributes.cs.
        private Dictionary<string, List<ToolCallEntry>> ValidateAttributeGroups(List<ToolCallEntry> allActions,
            Dictionary<string, List<ToolCallEntry>> groupActions, Dictionary<string, string> groupTypes,
            DryRunResult result, SessionContext session)
        {
            var planAttributes = AttributeNamesCreatedByPlan(allActions);
            var deferred = new Dictionary<string, List<ToolCallEntry>>(StringComparer.OrdinalIgnoreCase);

            foreach (var objName in groupActions.Keys.ToList())
            {
                var groupList = groupActions[objName];
                if (groupList.Any(ActionTarget.CreatesObject)) continue;

                groupTypes.TryGetValue(objName, out var declaredType);
                bool createdByPlan = planAttributes.Contains(objName);
                bool isAttribute;
                bool existsInKb = false;
                if (!string.IsNullOrWhiteSpace(declaredType))
                {
                    isAttribute = string.Equals(declaredType, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase);
                    if (isAttribute && !createdByPlan) existsInKb = AttributeExists(objName, session);
                }
                else if (createdByPlan)
                {
                    isAttribute = true;
                }
                else
                {
                    var resolved = ResolveExistingObjectType(objName, session);
                    isAttribute = string.Equals(resolved, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase);
                    existsInKb = isAttribute;
                }
                if (!isAttribute) continue;

                int errorsBefore = result.Errores.Count;
                if (!createdByPlan && !existsInKb)
                    result.Errores.Add($"{ActionTarget.AttributeType}:{objName}: el atributo no existe en la KB y el plan no lo crea " +
                                       "(se crea con create_object de su Transaction, si es la clave '{Nombre}Id', o con add_transaction_attribute).");
                else if (createdByPlan && groupList.Any(a => string.Equals(ToolNameNormalizer.Normalize(a.Tool),
                    UpdateProperty, StringComparison.OrdinalIgnoreCase)))
                {
                    deferred[objName] = groupList;
                    groupActions.Remove(objName);
                    groupTypes.Remove(objName);
                    continue;
                }
                else
                    foreach (var a in groupList)
                    {
                        // Atributo existente: la tool comprueba nombre y valor sin escribir.
                        if (string.Equals(ToolNameNormalizer.Normalize(a.Tool), UpdateProperty, StringComparison.OrdinalIgnoreCase))
                        {
                            var pars = new Dictionary<string, object>(a.Parameters) { ["validateOnly"] = true };
                            var error = InvokeProperty(pars, session);
                            if (error != null)
                                result.Errores.Add($"{ActionTarget.AttributeType}:{objName}: {error}");
                        }
                        else result.Errores.AddRange(Validate(session, new[] { a }).Errores);
                    }

                result.GroupActionsHash[objName] = ComputeGroupHash(groupList);
                result.GroupErrors[objName] = result.Errores.Skip(errorsBefore).ToList();
                groupActions.Remove(objName);
                groupTypes.Remove(objName);
                Log.Info($"[DryRun] '{objName}' es un atributo: validado sin temporal ({result.Errores.Count - errorsBefore} error(es)).");
            }
            return deferred;
        }

        // Atributos que el plan crea: la clave "{Nombre}Id" de cada Transaction/BC nueva y los que agregan
        // add_transaction_attribute / add_transaction_level, y los subtipos de create_subtype_group / add_subtype.
        private static HashSet<string> AttributeNamesCreatedByPlan(IEnumerable<ToolCallEntry> actions)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions ?? Enumerable.Empty<ToolCallEntry>())
            {
                var n = ActionTarget.AutoKeyAttributeName(a) ?? ActionTarget.AddedAttributeName(a);
                if (n != null) names.Add(n);
                foreach (var spec in PlannedSubtypes(a)) names.Add(spec.Name);
            }
            return names;
        }

        private bool AttributeExists(string name, SessionContext session)
        {
            try
            {
                var r = _tools.Invoke("check_object_exists", new Dictionary<string, object>
                {
                    { "objectName", name },
                    { "objectType", ActionTarget.AttributeType }
                }, session);
                return r?.Success == true && r.Data != null && JObject.FromObject(r.Data).Value<bool?>("exists") == true;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] AttributeExists('{name}'): {ex.Message}");
                return false;
            }
        }
    }
}
