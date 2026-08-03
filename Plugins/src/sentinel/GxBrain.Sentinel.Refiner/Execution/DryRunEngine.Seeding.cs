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
        private void SeedTemporaryWithExistingState(string tempName, string objType, string realObjName, SessionContext session)
        {
            // 1. Variables (primitivas y basadas en atributo)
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

                            if (string.IsNullOrWhiteSpace(varName)) continue;
                            if (ImplicitVariables.Contains(varName)) continue;   // ya existe siempre, no copiar

                            var pars = new Dictionary<string, object>
                            {
                                { "objectName",  tempName },
                                { "objectType",  objType  },
                                { "variableName", varName },
                                { "description", "variable existente copiada para validación" },
                                // Bug real, catastrófico, reproducido: add_variable exige 'columnTitle'
                                // y este seed nunca lo mandaba — TODAS las variables fallaban al
                                // copiarse, siempre, así que el objeto temporal de validación quedaba
                                // vacío de variables en TODA modificación. El temporal es descartable
                                // (nunca lo ve un usuario), así que el nombre de la variable alcanza.
                                { "columnTitle", varName }
                            };

                            if (!string.IsNullOrWhiteSpace(basedOnAttr))
                                pars["basedOnAttribute"] = basedOnAttr;
                            else if (!string.IsNullOrWhiteSpace(dataType) && PrimitiveTypes.Contains(dataType))
                            {
                                pars["dataType"] = dataType;
                                if (length.HasValue && length.Value > 0) pars["length"] = length.Value;
                            }
                            else
                            {
                                // SDT u otro tipo complejo: se omite (necesitaría LinkSdtType, no solo
                                // dataType/length) — pero se avisa, para no perder de vista qué variables
                                // reales quedaron afuera del temporal de validación.
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': variable '&{varName}' con tipo '{dataType}' no copiada (no es primitivo ni basado en atributo).");
                                continue;
                            }

                            var addResult = _tools.Invoke("add_variable", pars, session);
                            if (addResult.Success)
                                seeded++;
                            else
                                // Bug real, reproducido: una variable real que no se pudo copiar al
                                // temporal se perdía en silencio — el DryRun seguía "probando" contra
                                // un objeto incompleto sin que nadie se enterara, y Sentinel terminaba
                                // "corrigiendo" con un add_variable que después chocaba porque la
                                // variable SÍ existía en el objeto real (duplicada).
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar variable '&{varName}' ({dataType}): {addResult.Error}");
                        }
                    }
                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {seeded} variables copiadas de '{realObjName}'.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando variables: {ex.Message}");
            }

            // 2. Estructura de niveles (Table): el temporal nace con un solo nivel (creado por
            // create_object). Si el objeto real tiene sub-niveles (ej. Factura → Líneas), cualquier
            // acción del plan que apunte a un levelIndex>0 fallaba con "Nivel X no existe" aunque el
            // plan fuera correcto — bug real, reproducido (Factura/Líneas, cálculo de Subtotal).
            if (string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
                || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase))
            {
                SeedTransactionLevels(tempName, objType, realObjName, session);
            }

            // 3. Parts de código (SourcePart, RulesPart, EventsPart según tipo)
            if (!CodePartsByType.TryGetValue(objType ?? "", out var parts)) return;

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

                    _tools.Invoke("set_part_content", new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType  },
                        { "partName",   partName  },
                        { "content",    content   }
                    }, session);

                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {partName} copiado de '{realObjName}'.");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando {partName}: {ex.Message}");
                }
            }
        }

        // Clona los sub-niveles del objeto real (con su atributo clave) al temporal, y los atributos
        // ya existentes de cada nivel (raíz incluida) — sin 'dataType', add_transaction_attribute
        // reutiliza el atributo global real en vez de crear uno nuevo, así reglas que lo referencien
        // (ej. Subtotal = Cantidad * Precio) validan contra un temporal completo. Solo corre si el
        // objeto real tiene más de un nivel: para Transactions simples (caso más común) no cambia nada,
        // se preserva el comportamiento anterior.
        private void SeedTransactionLevels(string tempName, string objType, string realObjName, SessionContext session)
        {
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
                    return;
                }

                var loJ = lr.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(lr.Data));
                var levels = loJ["levels"] as JArray;
                if (levels == null || levels.Count == 0) return;   // sin niveles, nada que clonar

                for (int idx = 0; idx < levels.Count; idx++)
                {
                    var levelName = levels[idx].Value<string>("levelName");

                    var ar = _tools.Invoke("get_transaction_attributes", new Dictionary<string, object>
                    {
                        { "objectName", realObjName },
                        { "objectType", objType },
                        { "levelIndex", idx }
                    }, session);
                    if (!ar.Success || ar.Data == null) continue;

                    var aoJ  = ar.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(ar.Data));
                    var attrs = aoJ["attributes"] as JArray ?? new JArray();
                    var keyAttr = attrs.FirstOrDefault(a => a.Value<bool>("isPrimaryKey"));

                    if (idx == 0)
                    {
                        // Raíz: el temporal ya tiene su propia clave auto-generada (create_object) —
                        // solo hace falta agregar los atributos NO clave del objeto real.
                        foreach (var a in attrs)
                        {
                            if (a.Value<bool>("isPrimaryKey")) continue;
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
        }

        // Agrega un atributo YA EXISTENTE en la KB real a un nivel del temporal. Sin 'dataType',
        // add_transaction_attribute busca el atributo global por nombre y lo reutiliza — no crea
        // uno nuevo, así que no hay riesgo de colisión con el atributo real.
        private void SeedExistingAttribute(string tempName, string objType, int levelIdx, JToken attrJson, SessionContext session)
        {
            var attrName = attrJson.Value<string>("name");
            if (string.IsNullOrWhiteSpace(attrName)) return;

            var r = _tools.Invoke("add_transaction_attribute", new Dictionary<string, object>
            {
                { "objectName", tempName },
                { "objectType", objType },
                { "attributeName", attrName },
                { "levelIndex", levelIdx },
                { "description", "atributo existente copiado para validación" },
                { "columnTitle", attrName }
            }, session);
            if (!r.Success)
                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar atributo '{attrName}' a nivel {levelIdx}: {r.Error}");
        }
    }
}
