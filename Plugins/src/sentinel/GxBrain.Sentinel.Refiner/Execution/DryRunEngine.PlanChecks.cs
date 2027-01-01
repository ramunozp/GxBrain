using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Comprobaciones que apply hace al ejecutar y que la validación en memoria o sin temporal no repetía.
    public partial class DryRunEngine
    {
        // Las tools rechazan la llamada si falta un parámetro requerido (ver KbToolBase.Execute).
        private List<string> MissingParameters(IEnumerable<ToolCallEntry> actions)
        {
            var errors = new List<string>();
            foreach (var a in actions)
            {
                var tool = ToolNameNormalizer.Normalize(a?.Tool);
                if (string.IsNullOrEmpty(tool)) continue;
                var missing = _tools.GetTool(tool)?.Parameters?
                    .Where(p => p.Required && string.IsNullOrWhiteSpace(GetParam(a, p.Name)))
                    .Select(p => p.Name).ToList();
                if (missing != null && missing.Count > 0)
                    errors.Add($"{tool} {GetParam(a, "objectName") ?? GetParam(a, "groupName")}: " +
                               $"falta el parámetro requerido '{string.Join("', '", missing)}'.");
            }
            return errors;
        }

        // Los grupos de subtipos sin consumidores en el plan solo se revisaban por formato: un supertipo
        // inexistente o un subtipo repetido recién fallaban al aplicar.
        // Los grupos que se crean como temporales ya informan su supertipo al ejecutar la tool real; su nombre
        // repetido no, porque el temporal usa otro.
        private List<string> SubtypeErrors(List<ToolCallEntry> actions, SubtypeTempPlan temporaries,
            SessionContext session)
        {
            var errors = new List<string>();
            var created = AttributeNamesCreatedByPlan(actions.Where(a => PlannedSubtypes(a).Count == 0));
            var subtypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
                foreach (var spec in PlannedSubtypes(a))
                {
                    if (string.IsNullOrWhiteSpace(spec.Name) || string.IsNullOrWhiteSpace(spec.Supertype)) continue;
                    var label = $"{ToolNameNormalizer.Normalize(a.Tool)} {GetParam(a, "groupName")}";
                    if (AttributeInKb(spec.Name, session) == true)
                        errors.Add($"{label}: ya existe un atributo llamado '{spec.Name}'; el subtipo es un atributo nuevo.");
                    if (temporaries?.Handles(a) != true && !created.Contains(spec.Supertype) && !subtypes.Contains(spec.Supertype)
                        && AttributeInKb(spec.Supertype, session) == false)
                        errors.Add($"{label}: el supertipo '{spec.Supertype}' (de '{spec.Name}') no existe en la KB " +
                                   "y el plan no lo crea.");
                    subtypes.Add(spec.Name);
                }
            return errors;
        }

        // null = no se pudo saber (no se rechaza por eso).
        private bool? AttributeInKb(string name, SessionContext session)
        {
            try
            {
                var r = _tools.Invoke("check_object_exists", new Dictionary<string, object>
                {
                    { "objectName", name },
                    { "objectType", ActionTarget.AttributeType }
                }, session);
                if (r?.Success != true || r.Data == null) return null;
                return JObject.FromObject(r.Data).Value<bool?>("exists");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] No se pudo comprobar el atributo '{name}': {ex.Message}");
                return null;
            }
        }
    }
}
