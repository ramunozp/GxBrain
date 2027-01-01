using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Aplica sobre un temporal las acciones de metadata (variables/atributos/niveles) ya preparadas.
    public partial class DryRunEngine
    {
        private void ApplyMetadataActions(List<ToolCallEntry> prepared, int first, int noBatchUntil,
            GroupDryRunState state, string objName, DryRunResult result, SessionContext session,
            CancellationToken cancellationToken)
        {
            var tempName = state.TempName;
            var objType = state.ObjType;
            for (int i = first; i < prepared.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (i >= noBatchUntil)
                {
                    int count = TransactionBatch.Length(prepared, i);
                    if (count > 1)
                    {
                        var batch = TryBatch(prepared, i, count, session);
                        if (batch != null)
                        {
                            state.CreatedAttrNames.AddRange(CreatedAttributes(batch));
                            i += count - 1;
                            continue;
                        }
                        noBatchUntil = i + count;
                    }
                }
                var tool = prepared[i].Tool;
                var pars = prepared[i].Parameters;
                var r = _tools.Invoke(tool, pars, session);
                if (!r.Success)
                {
                    LogTempSetPartFailure(tool, pars, tempName, objName, r.Error);
                    var rawObjName = pars.TryGetValue("objectName", out var on) && on != null ? on.ToString() : "?";
                    Log.Warn($"[DryRun/ToolError] tool='{tool}' objectName='{rawObjName}' tempName='{tempName}' realName='{objName}' error CRUDO: {r.Error}");
                    var filteredError = FilterUncopiedVariableErrors(tempName, objName, tool, pars, r.Error);
                    if (filteredError == null) { continue; }   // todos los errores eran por variables no copiables
                    var errMsg = SanitizeTempName(filteredError, tempName, objName);
                    if (!IsDerivedFromPriorError(errMsg, result.Errores))
                        result.Errores.Add($"{objType}:{objName}: {errMsg}");
                    else
                        Log.Debug($"[DryRun] Error derivado (omitiendo) en '{objName}' accion {tool}: {errMsg}");
                    state.SkipPassB = true;
                    continue;
                }
                // Atributo global creado de verdad (no uno que ya existía) — anotarlo para borrarlo en la
                // limpieza final. Solo si 'attributeCreated'=true: uno preexistente NO se toca, sería borrar
                // datos reales del usuario.
                if ((string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tool, "add_transaction_level", StringComparison.OrdinalIgnoreCase)) && r.Data != null)
                {
                    try
                    {
                        var jo = r.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(r.Data));
                        if (jo.Value<bool?>("attributeCreated") == true)
                        {
                            var createdAttrName = jo.Value<string>("attributeName") ?? jo.Value<string>("keyAttribute");
                            if (!string.IsNullOrWhiteSpace(createdAttrName))
                                state.CreatedAttrNames.Add(createdAttrName);
                        }
                    }
                    catch (Exception ex) { Log.Warn($"[DryRun] No se pudo leer attributeCreated de add_transaction_attribute: {ex.Message}"); }
                }
            }
        }
    }
}
