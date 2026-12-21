using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;
using Newtonsoft.Json;

namespace GxBrain.Sentinel.Execution
{
    // Diagnóstico (solo logs): cuando set_part_content falla sobre un temporal GxBTmp_, deja en el log
    // el contexto necesario para reconstruir el error sin hacerlo a mano.
    public partial class DryRunEngine
    {
        private static readonly Regex ErrorLineRegex =
            new Regex(@"Line:?\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private void LogTempSetPartFailure(string tool, IDictionary<string, object> pars, string tempName, string objName, string error)
        {
            try
            {
                if (!string.Equals(tool, "set_part_content", StringComparison.OrdinalIgnoreCase)) return;
                string target = pars != null && pars.TryGetValue("objectName", out var on) && on != null ? on.ToString() : null;
                if (target == null || !target.StartsWith("GxBTmp_", StringComparison.OrdinalIgnoreCase)) return;

                string part = pars.TryGetValue("partName", out var pn) && pn != null ? pn.ToString() : "?";
                string content = pars.TryGetValue("content", out var ct) && ct != null ? ct.ToString() : "";
                Log.Warn($"[DryRun/SetPartFalló] temporal='{target}' largo={target.Length} objetoReal='{objName}' part='{part}' error={error}");

                var lines = content.Replace("\r\n", "\n").Split('\n');
                var seen = new HashSet<int>();
                foreach (Match m in ErrorLineRegex.Matches(error ?? ""))
                {
                    int n = int.Parse(m.Groups[1].Value);
                    if (!seen.Add(n)) continue;
                    string text = n >= 1 && n <= lines.Length ? lines[n - 1] : "(línea fuera de rango; el contenido tiene " + lines.Length + " líneas)";
                    Log.Warn($"[DryRun/SetPartFalló] línea {n} del contenido intentado: {text}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun/SetPartFalló] no se pudo registrar el detalle del fallo: {ex.Message}");
            }
        }

        // Re-lee las variables del temporal y las loguea con todos los campos.
        private void LogTempVariables(string tempName, string objType, SessionContext session)
        {
            try
            {
                var r = _tools.Invoke("get_variables_part", new Dictionary<string, object>
                {
                    { "objectName", tempName },
                    { "objectType", objType }
                }, session);
                if (r == null || !r.Success)
                {
                    Log.Warn($"[DryRun/VariablesTemporal] '{tempName}': get_variables_part falló: {r?.Error}");
                    return;
                }
                Log.Warn($"[DryRun/VariablesTemporal] '{tempName}' largo={tempName.Length}: {JsonConvert.SerializeObject(r.Data)}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun/VariablesTemporal] '{tempName}': error releyendo variables: {ex.Message}");
            }
        }
    }
}
