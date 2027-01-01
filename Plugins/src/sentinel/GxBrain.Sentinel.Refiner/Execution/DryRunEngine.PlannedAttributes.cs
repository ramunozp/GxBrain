using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Sentinel.Execution
{
    // Cambios sobre atributos que el plan menciona (dominio, fórmula, tipo...): se ejecutan con la misma tool
    // que al aplicar, sobre el atributo temporal, después de crear todos los temporales y antes del código.
    public partial class DryRunEngine
    {
        private const string UpdateProperty = "update_object_property";

        private void ValidatePlannedAttributes(Dictionary<string, List<ToolCallEntry>> attributeGroups,
            Dictionary<string, string> attrRenameMap, Dictionary<string, string> objectRenameMap,
            DryRunResult result, SessionContext session, CancellationToken cancellationToken)
        {
            foreach (var group in attributeGroups)
            {
                var errorsBefore = result.Errores.Count;
                bool temporary = attrRenameMap.TryGetValue(group.Key, out var tempName);
                // Referencia a un atributo que ya existe: se comprueba sobre el real sin escribir.
                bool exists = !temporary && AttributeInKb(group.Key, session) == true;
                if (!temporary && !exists)
                {
                    // Sin atributo donde probar (p. ej. un subtipo sin uso): solo la comprobación barata.
                    result.Errores.AddRange(Validate(session, group.Value).Errores);
                    Log.Warn($"[DryRun] '{group.Key}': no hay atributo donde probar sus cambios antes de aplicar.");
                }
                else
                    foreach (var a in group.Value)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!string.Equals(ToolNameNormalizer.Normalize(a.Tool), UpdateProperty, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Errores.AddRange(Validate(session, new[] { a }).Errores);
                            continue;
                        }
                        var pars = RemapPropertyValue(a.Parameters, attrRenameMap, objectRenameMap);
                        if (temporary) pars["objectName"] = tempName;
                        else pars["validateOnly"] = true;
                        var error = InvokeProperty(pars, session);
                        if (error == null) continue;
                        var message = SanitizeAll(error, attrRenameMap, objectRenameMap);
                        if (!IsDerivedFromPriorError(message, result.Errores))
                            result.Errores.Add($"{ActionTarget.AttributeType}:{group.Key}: {message}");
                    }
                result.GroupActionsHash[group.Key] = ComputeGroupHash(group.Value);
                result.GroupErrors[group.Key] = result.Errores.Skip(errorsBefore).ToList();
            }
        }

        private string InvokeProperty(Dictionary<string, object> pars, SessionContext session)
        {
            try
            {
                var r = _tools.Invoke(UpdateProperty, pars, session);
                return r.Success ? null : r.Error;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción probando una propiedad de atributo: {ex.Message}");
                return ex.Message;
            }
        }

        // El valor puede nombrar un dominio (con o sin módulo) o atributos de una fórmula, que en la
        // validación existen con su nombre temporal (los dominios, en la raíz).
        private static Dictionary<string, object> RemapPropertyValue(Dictionary<string, object> pars,
            Dictionary<string, string> attrRenameMap, Dictionary<string, string> objectRenameMap)
        {
            var copy = new Dictionary<string, object>(pars ?? new Dictionary<string, object>());
            if (!copy.TryGetValue("propertyValue", out var v) || !(v is string value) || value.Length == 0) return copy;
            foreach (var kv in objectRenameMap)
                value = Regex.Replace(value, $@"(?<![\w.])(?:\w+\.)*?\b{Regex.Escape(kv.Key)}\b", kv.Value,
                    RegexOptions.IgnoreCase);
            foreach (var kv in attrRenameMap)
                value = Regex.Replace(value, $@"\b{Regex.Escape(kv.Key)}\b", kv.Value, RegexOptions.IgnoreCase);
            copy["propertyValue"] = value;
            return copy;
        }

        private static string SanitizeAll(string error, Dictionary<string, string> attrRenameMap,
            Dictionary<string, string> objectRenameMap)
        {
            foreach (var kv in attrRenameMap.Concat(objectRenameMap))
                error = error.Replace(kv.Value, kv.Key);
            return error;
        }

        // Un resultado reusado no recrea temporales: el objeto que crea el atributo (y el que nombra el
        // valor, p. ej. un dominio) tiene que volver a construirse.
        private static IEnumerable<string> ProvidersOf(Dictionary<string, List<ToolCallEntry>> attributeGroups,
            List<string> simulated, Dictionary<string, List<ToolCallEntry>> groupActions)
        {
            foreach (var objName in simulated)
            {
                var provides = ProvidedAttributes(groupActions[objName]).Any(attributeGroups.ContainsKey);
                var named = attributeGroups.Values.SelectMany(g => g)
                    .Any(a => (GetParam(a, "propertyValue") ?? string.Empty).Split('.').Last().Trim()
                        .Equals(objName, StringComparison.OrdinalIgnoreCase));
                if (provides || named) yield return objName;
            }
        }
    }
}
