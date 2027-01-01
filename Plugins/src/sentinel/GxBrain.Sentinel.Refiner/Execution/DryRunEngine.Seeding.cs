using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Siembra el temporal con el estado real del objeto (variables, niveles, atributos, parts de
    // código) antes de aplicar el plan encima — ver ValidateStrong en DryRunEngine.cs.
    public partial class DryRunEngine
    {
        // Parts de código por tipo de objeto. WebForm/Form/SDTPart/TablePart se omiten:
        // son partes de estructura/layout compleja que no afectan la validación de código.
        private static readonly Dictionary<string, string[]> CodePartsByType =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Procedure",    new[] { "SourcePart", "RulesPart" } },
            { "DataProvider", new[] { "SourcePart", "RulesPart" } },
            { "Report",       new[] { "SourcePart", "RulesPart" } },
            { "Transaction",  new[] { "RulesPart", "EventsPart" } },
            { "WebPanel",     new[] { "RulesPart", "EventsPart" } },
            { "Panel",        new[] { "RulesPart", "EventsPart" } },
            { "BC",           new[] { "RulesPart", "EventsPart" } },
        };

        // Tool de lectura por nombre de Part.
        private static readonly Dictionary<string, string> ReadToolByPart =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "SourcePart", "get_source_part" },
            { "RulesPart",  "get_rules_part"  },
            { "EventsPart", "get_events_part" },
        };

        // Copia el estado actual (variables + parts de código) del objeto real al temporal,
        // para que GeneXus valide el plan contra el estado completo del objeto, no contra uno vacío.
        // Devuelve la clave real de la raíz de una Transaction (el temporal la tiene como '{temporal}Id').
        private string SeedTemporaryWithExistingState(string tempName, string objType, string realObjName, SessionContext session,
            Dictionary<string, string> typeMap = null)
        {
            // 1. Variables: copia fiel con la tool interna copy_variables (clona cada Variable del SDK:
            // SDT, colección, External Object, tipos de usuario, LONGVARCHAR/CHARACTER...). Si la tool no
            // está o falla entera, se usa el bucle viejo add_variable (solo primitivas/basadas en atributo).
            SeedVariables(tempName, objType, realObjName, session, typeMap);

            string rootKey = null;

            // 2. Estructura de niveles (Table): el temporal nace con un solo nivel (creado por
            // create_object). Si el objeto real tiene sub-niveles (ej. Factura → Líneas), cualquier
            // acción del plan que apunte a un levelIndex>0 fallaba con "Nivel X no existe" aunque el
            // plan fuera correcto — bug real, reproducido (Factura/Líneas, cálculo de Subtotal).
            if (string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
                || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase))
            {
                rootKey = SeedTransactionLevels(tempName, objType, realObjName, session);
            }

            // 3. Parts de código (SourcePart, RulesPart, EventsPart según tipo)
            if (!CodePartsByType.TryGetValue(objType ?? "", out var parts)) return rootKey;

            foreach (var partName in parts)
            {
                if (!ReadToolByPart.TryGetValue(partName, out var readTool)) continue;
                try
                {
                    var rp = _tools.Invoke(readTool, new Dictionary<string, object>
                    {
                        { "objectName", realObjName },
                        { "objectType", objType }
                    }, session);

                    if (!rp.Success || rp.Data == null) continue;

                    // El contenido viene en el campo "source", "rules" o "events" según la tool.
                    var joP = rp.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(rp.Data));
                    var content = joP.Value<string>("source")
                               ?? joP.Value<string>("rules")
                               ?? joP.Value<string>("events")
                               ?? joP.Value<string>("content");

                    if (string.IsNullOrWhiteSpace(content)) continue;
                    content = ReplaceOwnKey(content, rootKey, tempName);

                    var seedPars = new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType  },
                        { "partName",   partName  },
                        { "content",    content   }
                    };
                    var sr = _tools.Invoke("set_part_content", seedPars, session);

                    if (sr != null && sr.Success)
                    {
                        Log.Debug($"[DryRun] SeedTemp '{tempName}': {partName} copiado de '{realObjName}'.");
                    }
                    else
                    {
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': {partName} NO copiado de '{realObjName}': {sr?.Error}");
                        LogTempSetPartFailure("set_part_content", seedPars, tempName, realObjName, sr?.Error);
                        LogTempVariables(tempName, objType, session);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando {partName}: {ex.Message}");
                }
            }
            return rootKey;
        }

        // Dentro de su propia Transaction la clave real se llama como en el temporal. '&Nombre' es una variable
        // y 'x.Nombre' un miembro: no se tocan.
        private static string ReplaceOwnKey(string code, string realKey, string tempName)
            => string.IsNullOrEmpty(realKey) || string.IsNullOrEmpty(code) ? code
                : System.Text.RegularExpressions.Regex.Replace(code,
                    $@"(?<![&.\w]|&amp;){System.Text.RegularExpressions.Regex.Escape(realKey)}\b", tempName + "Id",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static void RemapOwnKey(Dictionary<string, object> pars, string realKey, string tempName)
        {
            if (string.IsNullOrEmpty(realKey)) return;
            foreach (var key in CodeBearingParamKeys)
                if (pars.TryGetValue(key, out var v) && v is string code)
                    pars[key] = ReplaceOwnKey(code, realKey, tempName);
            if (pars.TryGetValue("columns", out var c) && c is string columns)
                pars["columns"] = ReplaceOwnKey(columns, realKey, tempName);
        }

        // La clave automática es numérica: si la real no lo es, se le copia el tipo.
        private void CopyKeyType(string tempName, string objType, JToken key, SessionContext session)
        {
            var type = PrimitiveName(key.Value<string>("type"));
            if (type == null || type == "Numeric") return;
            var r = _tools.Invoke("add_transaction_attribute", new Dictionary<string, object>
            {
                { "objectName", tempName }, { "objectType", objType }, { "attributeName", tempName + "Id" },
                { "dataType", type }, { "length", key.Value<int?>("length") ?? 0 }, { "levelIndex", 0 },
                { "description", "clave con el tipo de la real" }, { "columnTitle", "Id" }
            }, session);
            if (!r.Success) Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar el tipo de la clave: {r.Error}");
        }

        // Clona los sub-niveles del objeto real (con su atributo clave) al temporal, y los atributos
        // ya existentes de cada nivel (raíz incluida) — sin 'dataType', add_transaction_attribute
        // reutiliza el atributo global real en vez de crear uno nuevo, así reglas que lo referencien
        // (ej. Subtotal = Cantidad * Precio) validan contra un temporal completo. Solo corre si el
        // objeto real tiene más de un nivel: para Transactions simples (caso más común) no cambia nada,
        // se preserva el comportamiento anterior.
        private string SeedTransactionLevels(string tempName, string objType, string realObjName, SessionContext session)
        {
            string rootKey = null;
            try
            {
                Log.Debug($"[DryRun/Seed] get_transaction_levels sobre objeto REAL: realObjName='{realObjName}' tempName='{tempName}' session='{session?.SessionId}'");
                var lr = _tools.Invoke("get_transaction_levels", new Dictionary<string, object>
                {
                    { "objectName", realObjName },
                    { "objectType", objType }
                }, session);
                if (!lr.Success || lr.Data == null)
                {
                    Log.Warn($"[DryRun/Seed] get_transaction_levels('{realObjName}') falló: Success={lr.Success} Error={lr.Error}");
                    return rootKey;
                }

                var loJ = lr.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(lr.Data));
                var levels = loJ["levels"] as JArray;
                if (levels == null || levels.Count == 0) return rootKey;   // sin niveles, nada que clonar

                for (int idx = 0; idx < levels.Count; idx++)
                {
                    var levelName = levels[idx].Value<string>("levelName");

                    var ar = _tools.Invoke("get_transaction_attributes", new Dictionary<string, object>
                    {
                        { "objectName", realObjName },
                        { "objectType", objType },
                        { "levelIndex", idx },
                        { "fromStructure", true }
                    }, session);
                    if (!ar.Success || ar.Data == null) continue;

                    var aoJ  = ar.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(ar.Data));
                    var attrs = aoJ["attributes"] as JArray ?? new JArray();
                    var keyAttr = attrs.FirstOrDefault(a => a.Value<bool>("isPrimaryKey"));

                    if (idx == 0)
                    {
                        // Raíz: el temporal ya tiene su propia clave auto-generada (create_object) —
                        // solo hace falta agregar los atributos NO clave del objeto real.
                        if (keyAttr != null)
                        {
                            rootKey = keyAttr.Value<string>("name");
                            CopyKeyType(tempName, objType, keyAttr, session);
                        }
                        foreach (var a in attrs)
                        {
                            // El resto de una clave compuesta sí se copia.
                            if (ReferenceEquals(a, keyAttr)) continue;
                            SeedExistingAttribute(tempName, objType, idx, a, session);
                        }
                        continue;
                    }

                    // Sub-nivel: no existe todavía en el temporal — crearlo con su atributo clave real.
                    if (keyAttr == null)
                    {
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': nivel '{levelName}' sin atributo clave detectable — no se pudo clonar.");
                        continue;
                    }
                    var keyName = keyAttr.Value<string>("name");

                    var addLevel = _tools.Invoke("add_transaction_level", new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType },
                        { "levelName", levelName },
                        { "keyAttributeName", keyName },
                        { "parentLevelIndex", idx - 1 },
                        { "description", $"Nivel {levelName} copiado para validación" }
                    }, session);
                    if (!addLevel.Success)
                    {
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo clonar nivel '{levelName}': {addLevel.Error}");
                        continue;
                    }

                    foreach (var a in attrs)
                    {
                        if (string.Equals(a.Value<string>("name"), keyName, StringComparison.OrdinalIgnoreCase)) continue;
                        SeedExistingAttribute(tempName, objType, idx, a, session);
                    }
                }

                Log.Debug($"[DryRun] SeedTemp '{tempName}': {levels.Count - 1} sub-nivel(es) clonado(s) de '{realObjName}'.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error clonando niveles: {ex.Message}");
            }
            return rootKey;
        }

        // Agrega un atributo YA EXISTENTE en la KB real a un nivel del temporal. Sin 'dataType',
        // add_transaction_attribute busca el atributo global por nombre y lo reutiliza — no crea
        // uno nuevo, así que no hay riesgo de colisión con el atributo real.
        private void SeedExistingAttribute(string tempName, string objType, int levelIdx, JToken attrJson, SessionContext session)
        {
            var attrName = attrJson.Value<string>("name");
            if (string.IsNullOrWhiteSpace(attrName)) return;

            var pars = new Dictionary<string, object>
            {
                { "objectName", tempName },
                { "objectType", objType },
                { "attributeName", attrName },
                { "levelIndex", levelIdx },
                { "description", "atributo existente copiado para validación" },
                { "columnTitle", attrName }
            };
            // Clave compuesta: el resto de las claves del nivel también son clave.
            if (attrJson.Value<bool?>("isPrimaryKey") == true) pars["isPrimaryKey"] = true;
            var r = _tools.Invoke("add_transaction_attribute", pars, session);
            if (!r.Success)
                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar atributo '{attrName}' a nivel {levelIdx}: {r.Error}");
        }
    }
}
