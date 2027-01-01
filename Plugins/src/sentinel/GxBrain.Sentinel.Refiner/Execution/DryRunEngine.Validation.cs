using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Nivel barato de validación (sin crear objetos temporales) — ver Validate/ValidateStrong.
    public partial class DryRunEngine
    {
        public DryRunResult Validate(SessionContext session, IEnumerable<ToolCallEntry> actions)
        {
            var result = new DryRunResult { DryRunNivel = "barato" };
            if (actions == null) return result;

            var list = actions.Where(a => a != null).ToList();
            // Variables que el MISMO plan declara (primitivas + SDT). Se pasan a validate_part_syntax como
            // 'pendingVariables' para validar el código contra el ESTADO FUTURO (con esas variables ya creadas).
            var pendingVars = BuildPendingVariablesJson(list);

            foreach (var action in list)
            {
                action.Tool = ToolNameNormalizer.Normalize(action.Tool);
                try
                {
                    var error = ValidateCheap(action, session, pendingVars);
                    if (!string.IsNullOrEmpty(error))
                    {
                        result.Errores.Add(error);
                        Log.Warn($"[DryRun] '{action.Tool}' no validó: {error}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[DryRun] excepción validando '{action.Tool}': {ex.Message}");
                    // no se bloquea por una excepción del propio dry-run
                }
            }

            result.Executable = result.Errores.Count == 0;
            Log.Info($"[DryRun] Resultado: ejecutable={result.Executable}, errores={result.Errores.Count}.");
            return result;
        }

        private string ValidateCheap(ToolCallEntry a, SessionContext session, string pendingVars)
        {
            var objName = GetParam(a, "objectName");
            var objType = GetParam(a, "objectType");

            switch (a.Tool)
            {
                case "create_object":
                {
                    // temporary=true crea en memoria sin guardar → valida la creación sin tocar la KB.
                    var p = new Dictionary<string, object>(a.Parameters ?? new Dictionary<string, object>());
                    p["temporary"] = true;
                    var r = _tools.Invoke("create_object", p, session);
                    return r.Success ? null : $"Crear {objType}:{objName}: {r.Error}";
                }

                // SubType Group: usa 'groupName' (no 'objectName'), así que llega aquí como acción huérfana.
                // validateOnly revisa solo el formato (subtipos, repetidos, descripción) sin tocar la KB:
                // la existencia de los supertipos se comprueba al aplicar, porque el plan puede crearlos antes.
                case "create_subtype_group":
                case "add_subtype":
                {
                    var p = new Dictionary<string, object>(a.Parameters ?? new Dictionary<string, object>());
                    p["validateOnly"] = true;
                    var r = _tools.Invoke(a.Tool, p, session);
                    return r.Success ? null : $"{a.Tool} {GetParam(a, "groupName")}: {r.Error}";
                }

                case "add_event":      return ValidateSyntax(a, GetParam(a, "eventCode"), objName, objType, session, pendingVars, "EventsPart");
                case "add_rule":       return ValidateSyntax(a, GetParam(a, "rule"),      objName, objType, session, pendingVars, "RulesPart");
                case "set_part_content": return ValidateSyntax(a, GetParam(a, "content"), objName, objType, session, pendingVars, GetParam(a, "partName"));

                // Sin validación de sintaxis aplicable en nivel barato, PERO igual hay que rechazar
                // tools que no existen — antes cualquier nombre desconocido (ej. una tool alucinada por
                // el LLM, como "question") pasaba en silencio por aquí con Errores=0, y ese plan corrupto
                // se colaba como si estuviera validado (bug real, verificado en log). Si es una tool
                // real de GxBrain sin validación de sintaxis propia (add_variable, delete_object, etc.),
                // sigue sin bloquear; solo bloquea lo que ni siquiera está registrado.
                default:
                    if (!string.IsNullOrEmpty(a.Tool) && !_knownToolNames.Contains(a.Tool))
                        return $"Tool desconocida '{a.Tool}' — no es una tool real de GxBrain (posible alucinación del modelo).";
                    return null;
            }
        }

        private string ValidateSyntax(ToolCallEntry a, string code, string objName, string objType,
            SessionContext session, string pendingVars, string partName = null)
        {
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(objName))
                return null;

            var p = new Dictionary<string, object>
            {
                { "objectName", objName },
                { "code", code }
            };
            if (!string.IsNullOrEmpty(objType)) p["objectType"] = objType;
            if (!string.IsNullOrEmpty(partName)) p["partName"] = partName;
            // Validar contra el estado futuro: las variables que el plan declara (clave del bug de Messages).
            if (!string.IsNullOrWhiteSpace(pendingVars)) p["pendingVariables"] = pendingVars;

            var r = _tools.Invoke("validate_part_syntax", p, session);

            if (!r.Success)
            {
                // Si el objeto aún no existe (plan crea+modifica), validate_part_syntax no aplica aquí:
                // esos planes se validan en ValidateStrong contra un temporal. No bloquear.
                var ferr = r.Error ?? string.Empty;
                if (ferr.IndexOf("no existe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ferr.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ferr.IndexOf("no encontrado", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Log.Debug($"[DryRun] validate_part_syntax omitido para '{objName}' (objeto inexistente aún).");
                    return null;
                }
                return $"{objType}:{objName}: {ferr}";
            }

            // La tool corrió OK: hay que LEER el resultado (isValid/hasErrors). Antes esto se ignoraba
            // (solo se miraba r.Success) → el DryRun NUNCA detectaba errores de sintaxis. Este es el agujero.
            if (!ResultIsValid(r.Data, out var errText))
                return $"{objType}:{objName}: {errText}";

            return null;
        }

        // Lee { isValid, hasErrors, errorText } del resultado de validate_part_syntax. Devuelve true si el
        // código es válido; si no, expone el error real de GeneXus. Si no se puede leer, no bloquea.
        private static bool ResultIsValid(object data, out string errText)
        {
            errText = null;
            if (data == null) return true;
            try
            {
                var jo = data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(data));
                bool isValid   = jo.Value<bool?>("isValid") ?? true;
                bool hasErrors = jo.Value<bool?>("hasErrors") ?? false;
                if (isValid && !hasErrors) return true;

                errText = jo.Value<string>("errorText");
                if (string.IsNullOrWhiteSpace(errText)) errText = jo.Value<string>("fullText");
                if (string.IsNullOrWhiteSpace(errText)) errText = "el código no es válido para GeneXus.";
                return false;
            }
            catch { return true; }   // si el resultado no es legible, no bloquear por el propio dry-run
        }

        // Arma el JSON de pendingVariables a partir de las acciones del plan que declaran variables:
        // add_variable (primitivas: dataType/length) y add_sdt_variable (SDT: sdtName/isCollection/sdtModule).
        private static string BuildPendingVariablesJson(List<ToolCallEntry> actions)
        {
            var arr = new JArray();
            foreach (var a in actions)
            {
                var tool = ToolNameNormalizer.Normalize(a?.Tool);
                bool isPrimitive = string.Equals(tool, "add_variable", StringComparison.OrdinalIgnoreCase);
                bool isSdt       = string.Equals(tool, "add_sdt_variable", StringComparison.OrdinalIgnoreCase);
                if (!isPrimitive && !isSdt) continue;

                var p = a.Parameters;
                if (p == null) continue;

                var varName = GetParam(a, "variableName");
                if (string.IsNullOrWhiteSpace(varName)) continue;

                var o = new JObject { ["variableName"] = varName };
                if (isSdt)
                {
                    var sdtName = GetParam(a, "sdtName");
                    if (!string.IsNullOrWhiteSpace(sdtName)) o["sdtName"] = sdtName;
                    var sdtModule = GetParam(a, "sdtModule");
                    if (!string.IsNullOrWhiteSpace(sdtModule)) o["sdtModule"] = sdtModule;
                    var isColl = GetParam(a, "isCollection");
                    if (!string.IsNullOrWhiteSpace(isColl) &&
                        bool.TryParse(isColl, out var ic)) o["isCollection"] = ic;
                }
                else
                {
                    var dataType = GetParam(a, "dataType");
                    if (!string.IsNullOrWhiteSpace(dataType)) o["dataType"] = dataType;
                    var len = GetParam(a, "length");
                    if (!string.IsNullOrWhiteSpace(len) && int.TryParse(len, out var li) && li > 0) o["length"] = li;
                }
                arr.Add(o);
            }
            return arr.Count == 0 ? null : arr.ToString(Formatting.None);
        }
    }
}
