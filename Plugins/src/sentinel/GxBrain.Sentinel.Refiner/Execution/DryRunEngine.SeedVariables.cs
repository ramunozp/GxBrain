using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Copia de variables del objeto real al temporal + filtro de falsos errores por variables que no
    // se pudieron copiar (ver UncopiedVariableErrorFilter).
    public partial class DryRunEngine
    {
        // Variables reales que NO se pudieron copiar a cada temporal (clave: nombre del temporal).
        private readonly ConcurrentDictionary<string, HashSet<string>> _uncopiedVarsByTemp =
            new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        private void SeedVariables(string tempName, string objType, string realObjName, SessionContext session,
            Dictionary<string, string> typeMap = null)
        {
            _uncopiedVarsByTemp.TryRemove(tempName, out _);
            var uncopied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool toolOk = false;
            try
            {
                var copyPars = new Dictionary<string, object>
                {
                    { "sourceObjectName", realObjName },
                    { "sourceObjectType", objType },
                    { "targetObjectName", tempName },
                    { "targetObjectType", objType }
                };
                if (typeMap != null) copyPars["typeMap"] = JsonConvert.SerializeObject(typeMap);
                var cr = _tools.Invoke(InternalToolNames.CopyVariables, copyPars, session);

                if (cr != null && cr.Success && cr.Data != null)
                {
                    toolOk = true;
                    var jo = cr.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(cr.Data));
                    foreach (var nc in (jo["notCopied"] as JArray) ?? new JArray())
                    {
                        var n = nc.Value<string>("name");
                        var reason = nc.Value<string>("reason") ?? "";
                        if (string.IsNullOrWhiteSpace(n)) continue;
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': variable '&{n}' no copiada: {reason}");
                        if (reason.IndexOf("ya existe", StringComparison.OrdinalIgnoreCase) < 0)
                            uncopied.Add(n);
                    }
                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {jo.Value<int?>("copiedCount") ?? 0} variables copiadas de '{realObjName}' (copy_variables).");
                }
                else
                {
                    Log.Warn($"[DryRun] SeedTemp '{tempName}': copy_variables no disponible o falló ({cr?.Error}); se usa add_variable como respaldo.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error en copy_variables: {ex.Message}; se usa add_variable como respaldo.");
            }

            if (!toolOk)
                SeedVariablesWithAddVariable(tempName, objType, realObjName, session, uncopied);

            if (uncopied.Count > 0)
                _uncopiedVarsByTemp[tempName] = uncopied;
        }

        // Respaldo: bucle viejo con add_variable (solo primitivas y basadas en atributo).
        private void SeedVariablesWithAddVariable(string tempName, string objType, string realObjName,
            SessionContext session, HashSet<string> uncopied)
        {
            try
            {
                var r = _tools.Invoke("get_variables_part", new Dictionary<string, object>
                {
                    { "objectName", realObjName },
                    { "objectType", objType }
                }, session);

                if (r.Success && r.Data != null)
                {
                    var jo   = r.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(r.Data));
                    var vars = jo["variables"] as JArray;
                    int seeded = 0;

                    if (vars != null)
                    {
                        foreach (JObject v in vars)
                        {
                            var varName     = v.Value<string>("name");
                            var dataType    = v.Value<string>("dataType");
                            var length      = v.Value<int?>("length");
                            var basedOnAttr = v.Value<string>("basedOnAttribute");
                            var isColl      = v.Value<bool?>("isCollection") == true;

                            if (string.IsNullOrWhiteSpace(varName)) continue;
                            if (ImplicitVariables.Contains(varName)) continue;   // ya existe siempre, no copiar

                            var pars = new Dictionary<string, object>
                            {
                                { "objectName",  tempName },
                                { "objectType",  objType  },
                                { "variableName", varName },
                                { "description", "variable existente copiada para validación" },
                                // add_variable exige 'columnTitle'; el temporal es descartable.
                                { "columnTitle", varName }
                            };

                            if (isColl)
                            {
                                // add_variable no sabe marcar colección: no se copia (se registra abajo).
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': variable '&{varName}' es colección — no copiable con add_variable.");
                                uncopied.Add(varName);
                                continue;
                            }
                            if (!string.IsNullOrWhiteSpace(basedOnAttr))
                                pars["basedOnAttribute"] = basedOnAttr;
                            else if (!string.IsNullOrWhiteSpace(dataType) && PrimitiveTypes.Contains(dataType))
                            {
                                pars["dataType"] = dataType;
                                if (length.HasValue && length.Value > 0) pars["length"] = length.Value;
                            }
                            else
                            {
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': variable '&{varName}' con tipo '{dataType}' no copiada (no es primitivo ni basado en atributo).");
                                uncopied.Add(varName);
                                continue;
                            }

                            var addResult = _tools.Invoke("add_variable", pars, session);
                            if (addResult.Success)
                                seeded++;
                            else
                            {
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar variable '&{varName}' ({dataType}): {addResult.Error}");
                                if (addResult.Error == null || addResult.Error.IndexOf("ya existe", StringComparison.OrdinalIgnoreCase) < 0)
                                    uncopied.Add(varName);
                            }
                        }
                    }
                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {seeded} variables copiadas de '{realObjName}' (add_variable).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando variables: {ex.Message}");
            }
        }

        // Quita de 'error' los falsos errores causados por variables que no se pudieron copiar al temporal.
        // Devuelve null si no queda ningún error real; 'error' sin cambios si no hay variables no copiadas.
        private string FilterUncopiedVariableErrors(string tempName, string objName, string tool,
            IReadOnlyDictionary<string, object> pars, string error)
        {
            if (string.IsNullOrEmpty(error) || string.IsNullOrEmpty(tempName)
                || !_uncopiedVarsByTemp.TryGetValue(tempName, out var uncopied) || uncopied.Count == 0)
                return error;

            Dictionary<string, string> sources = null;
            if (string.Equals(tool, "set_part_content", StringComparison.OrdinalIgnoreCase) && pars != null
                && pars.TryGetValue("content", out var c) && c != null
                && pars.TryGetValue("partName", out var pn) && pn != null)
            {
                // Etiqueta que GeneXus usa en el mensaje: SourcePart → "Source", RulesPart → "Rules", EventsPart → "Events".
                var label = pn.ToString();
                if (label.EndsWith("Part", StringComparison.OrdinalIgnoreCase))
                    label = label.Substring(0, label.Length - 4);
                sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { label, c.ToString() } };
            }

            var omitted = new List<string>();
            var filtered = UncopiedVariableErrorFilter.Filter(error, uncopied, sources, omitted);
            if (omitted.Count > 0)
                Log.Warn($"[DryRun] '{objName}': {omitted.Count} error(es) omitidos por variable no copiable ({string.Join(", ", uncopied.Select(u => "&" + u))}): {string.Join(" | ", omitted.Take(5))}{(omitted.Count > 5 ? " ..." : "")}");
            return filtered;
        }
    }
}
