using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Core.Validation
{
    public static class PlanPreValidator
    {
        private static readonly Regex NoAcceptRx = new Regex(@"NoAccept\s*\(\s*(\w+)\s*\)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DefaultRx = new Regex(@"Default\s*\(\s*(\w+)\s*,",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ForEachRx = new Regex(@"For\s+Each\s+(\w+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex VariableRx = new Regex(@"&(\w+)",
            RegexOptions.Compiled);
        private static readonly Regex FunctionRx = new Regex(@"(\w+)\s*\(",
            RegexOptions.Compiled);
        private static readonly Regex AttributeAssignmentRx = new Regex(@"(\w+)\s*=",
            RegexOptions.Compiled);

        // ── Comentarios GeneXus ──────────────────────────────────
        // Comentarios multi-linea: /* ... */
        // RegexOptions.Singleline: el punto (.) captura saltos de linea (\n, \r)
        // El cuantificador lazy (*?) evita que un solo match se "coma" codigo entre bloques
        private static readonly Regex BlockCommentRx = new Regex(@"/\*.*?\*/",
            RegexOptions.Compiled | RegexOptions.Singleline);

        // Comentarios single-line: // hasta fin de linea
        // RegexOptions.Multiline: $ matchea fin de cada linea, no solo fin del string
        private static readonly Regex LineCommentRx = new Regex(@"//.*$",
            RegexOptions.Compiled | RegexOptions.Multiline);

        public static PreValidationResult Validate(
            List<ToolCallEntry> actions,
            IGxToolsWrapper toolsWrapper,
            SessionContext session)
        {
            var result = new PreValidationResult();
            if (actions == null || actions.Count == 0) return result;

            var knownObjectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var knownAttributeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var declaredVars = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var codeBlocks = new List<CodeBlock>();
            // Variables que el plan declara, por objeto (para validar contra el estado futuro)
            var pendingVarsByObject = new Dictionary<string, List<JObject>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a?.Tool == null) continue;

                var p = a.Parameters ?? new Dictionary<string, object>();
                var objName = SafeStr(p, "objectName");
                var objType = GetObjType(p, objName);
                var partName = SafeStr(p, "partName");

                switch (a.Tool.ToLowerInvariant())
                {
                    case "create_object":
                        CheckCreateObject(result, i, toolsWrapper, session, objName);
                        if (!string.IsNullOrWhiteSpace(objName))
                            knownObjectNames.Add(objName);
                        break;

                    case "add_transaction_attribute":
                        var attrName = SafeStr(p, "attributeName");
                        CheckAutoPk(result, i, objName, attrName);
                        CheckMissingDataType(result, i, toolsWrapper, session, objName, attrName, p);
                        CheckDuplicateAttribute(result, i, attrName, knownAttributeNames);
                        if (!string.IsNullOrWhiteSpace(attrName))
                            knownAttributeNames.Add(attrName);
                        break;

                    case "add_sdt_variable":
                        RegisterPendingVariable(pendingVarsByObject, objName, p);
                        break;

                    case "add_variable":
                        var varName = SafeStr(p, "variableName") ?? SafeStr(p, "name");
                        RegisterPendingVariable(pendingVarsByObject, objName, p);
                        if (!string.IsNullOrWhiteSpace(varName))
                        {
                            var objKey = objName ?? "";
                            if (!declaredVars.ContainsKey(objKey))
                                declaredVars[objKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            if (!declaredVars[objKey].Add(varName))
                                result.Errors.Add(new PreValidationError { ActionIndex = i, ToolName = "add_variable", Rule = "R6", Issue = $"Variable '&{varName}' ya fue declarada en este mismo plan para '{objName}' — duplicada.", IsBlocking = true });
                        }
                        break;

                    case "suggest_code_hunks":
                        var hunksJson = SafeStr(p, "hunks");
                        var hunksCode = ExtractHunksContent(hunksJson, result, i);
                        CheckCodeReferences(result, i, a.Tool, objName, hunksCode, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(hunksCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = partName, Code = hunksCode });
                        break;

                    // Contratos reales de las tools: add_rule → "rule"; add_event → "eventName" + "eventCode";
                    // set_part_content → "partName" + "content".
                    case "add_rule":
                        var ruleCode = SafeStr(p, "rule") ?? "";
                        CheckCodeReferences(result, i, a.Tool, objName, ruleCode, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(ruleCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = "RulesPart", Code = ruleCode });
                        break;

                    case "add_event":
                        var evtName = SafeStr(p, "eventName");
                        var evtCode = SafeStr(p, "eventCode") ?? "";
                        CheckCodeReferences(result, i, a.Tool, objName, evtCode, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(evtCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = "EventsPart", Code = WrapEvent(evtName, evtCode) });
                        break;

                    case "set_part_content":
                        var partCode = SafeStr(p, "content") ?? "";
                        CheckCodeReferences(result, i, a.Tool, objName, partCode, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(partCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = partName, Code = partCode });
                        break;

                    case "remove_transaction_attribute":
                        var remAttrName = SafeStr(p, "attributeName");
                        CheckAutoPkRemove(result, i, objName, remAttrName);
                        break;

                    case "delete_object":
                        CheckDeleteObject(result, i, toolsWrapper, session, objName);
                        break;

                    case "add_sdt_item":
                    case "add_sdt_level":
                        CheckSdtExists(result, i, toolsWrapper, session, objName, objType);
                        break;
                }
            }

            if (result.HasBlockingErrors && codeBlocks.Count > 0)
            {
                FallbackSyntaxValidation(result, codeBlocks, pendingVarsByObject, toolsWrapper, session);
            }

            return result;
        }

        // R4: create_object — ¿ya existe?
        private static void CheckCreateObject(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            var ex = ExistenceProbe.ObjectExists(tools, session, objName);
            if (ex.State == Existence.Exists)
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "create_object", Rule = "R4", Issue = $"El objeto '{objName}' ya existe en la KB. Si quieres modificarlo, usa las tools de modificación (add_transaction_attribute, set_part_content, etc.).", IsBlocking = true });
            else if (ex.State == Existence.Unknown)
                AddUnverified(result, idx, "create_object", "R4", $"duplicado del objeto '{objName}'", ex.Reason);
        }

        // R0: PK auto-generada — no removerla (es inmutable). Patrón 100% determinístico (nunca hay
        // un caso legítimo, ver comentario en PreValidationResult.ActionsToStrip) — se descarta la
        // acción en silencio en vez de rechazar todo el plan (pedido explícito del usuario, 2026-07-29).
        private static void CheckAutoPkRemove(PreValidationResult result, int idx, string objName, string attrName)
        {
            if (string.IsNullOrWhiteSpace(objName) || string.IsNullOrWhiteSpace(attrName)) return;
            if (!string.Equals(attrName, objName + "Id", StringComparison.OrdinalIgnoreCase)) return;
            result.ActionsToStrip.Add(idx);
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "remove_transaction_attribute", Rule = "R0", Issue = $"'{attrName}' es la clave primaria auto-generada de '{objName}' — no se puede remover. Acción descartada automáticamente, el resto del plan sigue.", IsBlocking = false });
        }

        // R1: PK auto-generada — no agregarla manualmente. Mismo criterio que R0: patrón
        // determinístico, se descarta la acción puntual en vez de rechazar todo el plan.
        private static void CheckAutoPk(PreValidationResult result, int idx, string objName, string attrName)
        {
            if (string.IsNullOrWhiteSpace(objName) || string.IsNullOrWhiteSpace(attrName)) return;
            if (!string.Equals(attrName, objName + "Id", StringComparison.OrdinalIgnoreCase)) return;
            result.ActionsToStrip.Add(idx);
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Rule = "R1", Issue = $"'{attrName}' es la clave primaria auto-generada de '{objName}' — GeneXus la crea sola al guardar. Acción descartada automáticamente, el resto del plan sigue.", IsBlocking = false });
        }

        // R2: atributo nuevo sin dataType
        private static void CheckMissingDataType(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName, string attrName,
            Dictionary<string, object> p)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (p.ContainsKey("dataType") && !string.IsNullOrWhiteSpace(SafeStr(p, "dataType"))) return;
            var ex = ExistenceProbe.ObjectExists(tools, session, attrName);
            if (ex.State == Existence.Exists) return;
            if (ex.State == Existence.Unknown)
            {
                AddUnverified(result, idx, "add_transaction_attribute", "R2", $"si el atributo '{attrName}' existe (no trae dataType)", ex.Reason);
                return;
            }
            // Atributo no existe como global y no tiene dataType → no se puede crear
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Rule = "R2", Issue = $"El atributo '{attrName}' no existe en la KB y no especificaste dataType. Agrega 'dataType' (ej: 'Numeric' o 'VarChar') y 'length' si es VarChar.", IsBlocking = true });
        }

        // R3: atributo duplicado en el mismo plan
        private static void CheckDuplicateAttribute(PreValidationResult result, int idx,
            string attrName, HashSet<string> known)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (known.Contains(attrName))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Rule = "R3", Issue = $"El atributo '{attrName}' ya aparece en otra acción del mismo plan — duplicado. Quítalo de una de las dos.", IsBlocking = true });
        }

        // R5: referencias a identificadores en código (reglas/eventos)
        private static void CheckCodeReferences(PreValidationResult result, int idx,
            string toolName, string objName, string code,
            IGxToolsWrapper tools, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            code = StripComments(code);

            foreach (Match m in NoAcceptRx.Matches(code))
                CheckAttrRef(result, idx, toolName, m.Groups[1].Value, "NoAccept", tools, session);
            foreach (Match m in DefaultRx.Matches(code))
                CheckAttrRef(result, idx, toolName, m.Groups[1].Value, "Default", tools, session);
            foreach (Match m in ForEachRx.Matches(code))
            {
                var id = m.Groups[1].Value;
                if (string.IsNullOrWhiteSpace(id) || id.StartsWith("&", StringComparison.Ordinal)) continue;
                var ex = ExistenceProbe.ObjectExists(tools, session, id);
                if (ex.State == Existence.NotExists)
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Rule = "R5", Issue = $"La tabla/transacción '{id}' en For Each no existe en la KB.", IsBlocking = true });
                else if (ex.State == Existence.Unknown)
                    AddUnverified(result, idx, toolName, "R5", $"'{id}' en For Each", ex.Reason);
            }
            foreach (Match m in FunctionRx.Matches(code))
            {
                var func = m.Groups[1].Value;
                if (string.IsNullOrWhiteSpace(func) || IsGeneXusKeyword(func)) continue;
                if (func.StartsWith("&", StringComparison.Ordinal)) continue;
                // AttributeOrIdExists ya consulta el nombre directo: una sola consulta por nombre.
                var ex = ExistenceProbe.AttributeOrIdExists(tools, session, func);
                if (ex.State == Existence.NotExists)
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Rule = "R5", Issue = $"La función/procedimiento '{func}' no existe en la KB.", IsBlocking = true });
                else if (ex.State == Existence.Unknown)
                    AddUnverified(result, idx, toolName, "R5", $"la función/procedimiento '{func}'", ex.Reason);
            }
            // Las variables (&x) se validan contra el plan actual, no contra la KB: sin chequeo aquí.
        }

        private static void CheckAttrRef(PreValidationResult result, int idx, string toolName,
            string id, string clause, IGxToolsWrapper tools, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            var ex = ExistenceProbe.AttributeOrIdExists(tools, session, id);
            if (ex.State == Existence.NotExists)
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Rule = "R5", Issue = $"'{id}' en {clause} no existe como atributo global ni como PK de una transacción.", IsBlocking = true });
            else if (ex.State == Existence.Unknown)
                AddUnverified(result, idx, toolName, "R5", $"'{id}' en {clause}", ex.Reason);
        }

        // R7: delete_object — ¿existe?
        private static void CheckDeleteObject(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            var ex = ExistenceProbe.ObjectExists(tools, session, objName);
            if (ex.State == Existence.NotExists)
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "delete_object", Rule = "R7", Issue = $"El objeto '{objName}' no existe en la KB — no hay nada que borrar.", IsBlocking = false });
            else if (ex.State == Existence.Unknown)
                AddUnverified(result, idx, "delete_object", "R7", $"si el objeto '{objName}' existe", ex.Reason);
        }

        // R8: SDT — ¿existe el SDT?
        private static void CheckSdtExists(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName, string objType)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            var ex = ExistenceProbe.ObjectExists(tools, session, objName);
            if (ex.State == Existence.NotExists)
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_sdt_item", Rule = "R8", Issue = $"El objeto '{objName}' no existe en la KB. Crea el SDT primero con create_object.", IsBlocking = true });
            else if (ex.State == Existence.Unknown)
                AddUnverified(result, idx, "add_sdt_item", "R8", $"si el SDT '{objName}' existe", ex.Reason);
        }

        // Advertencia no bloqueante: la consulta no pudo completarse; no es un hallazgo confirmado.
        private static void AddUnverified(PreValidationResult result, int idx, string toolName, string rule, string what, string reason)
        {
            result.Errors.Add(new PreValidationError
            {
                ActionIndex = idx, ToolName = toolName, Rule = rule, IsBlocking = false, IsInconclusive = true,
                Issue = $"No se pudo verificar {what} ({reason ?? "motivo desconocido"})."
            });
        }

        private static string SafeStr(Dictionary<string, object> p, string key)
        {
            if (p == null || !p.TryGetValue(key, out var v) || v == null) return null;
            return v.ToString();
        }

        private static string GetObjType(Dictionary<string, object> p, string objName)
        {
            return SafeStr(p, "objectType") ?? SafeStr(p, "type") ?? "";
        }

        private static readonly HashSet<string> GeneXusKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // estructuras de control y navegación
            "if","else","endif","do","while","enddo","for","endfor","each","endeach",
            "case","endcase","otherwise","for each","using",
            "new","endnew","delete","update","commit","rollback","return","print",
            "call","sub","endsub","event","endevent",
            // reglas declarativas
            "parm","pare","error","msg","warning",
            "noaccept","accept","default","serial","add","subtract","prompt","noprompt",
            "refcall","refmsg","equal","error_handler","submit","color","assignment",
            // eventos y triggers
            "start","refresh","load","exit",
            "afterinsert","afterupdate","afterdelete","aftercomplete","aftervalidate",
            "beforeinsert","beforeupdate","beforedelete","beforecomplete",
            "afterlevel","after","before","trackcontext","isvalid","after trn",
            // funciones built-in — numéricas
            "abs","round","trunc","mod","random","rseed",
            "max","min","sum","count","average","find",
            // funciones built-in — texto y conversión
            "len","substr","trim","str","val","chr","asc","concat",
            "upper","lower","nowait",
            // funciones built-in — fecha/hora
            "now","today","yesterday","tomorrow","date",
            "tdiff","ttoc","ctot","ymdtot","ymdhmstot","dtoymd","ymdtod","old",
            // funciones built-in — lógica
            "iif","empty","nullvalue","isnull","isnotnull",
            // tipos de dato
            "numeric","character","varchar","date","datetime",
            "boolean","longvarchar","blob","image","audio","video","geopoint",
            // literales / operadores / modificadores
            "true","false","null","not","and","or","xor",
            "in","out","input","output",
            // cláusulas SQL / For Each
            "where","order","when","none","defined","by","unique","skip",
            "blocking","distinct","inner","outer","left","right",
            "join","on","having","group","into"
        };

        private static bool IsGeneXusKeyword(string s) => GeneXusKeywords.Contains(s);

        private class CodeBlock
        {
            public int ActionIndex;
            public string ObjectName;
            public string ObjectType;
            public string PartName;
            public string Code;
        }

        private static readonly HashSet<string> PredefinedEvents =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Start", "Refresh", "Load", "After Trn", "Exit" };

        // Misma forma que arma add_event: predefinidos sin comillas, los de usuario entre comillas simples.
        // validate_part_syntax valida la Part completa, por eso el código se envuelve.
        private static string WrapEvent(string eventName, string code)
        {
            var n = (eventName ?? "").Trim().Trim('\'');
            var label = PredefinedEvents.Contains(n) ? n : "'" + n + "'";
            return "Event " + label + "\n" + code + "\nEndEvent\n";
        }

        private static void RegisterPendingVariable(Dictionary<string, List<JObject>> map, string objName, Dictionary<string, object> p)
        {
            if (string.IsNullOrWhiteSpace(objName) || p == null) return;
            var name = SafeStr(p, "variableName") ?? SafeStr(p, "name");
            if (string.IsNullOrWhiteSpace(name)) return;
            var spec = new JObject { ["variableName"] = name };
            foreach (var key in new[] { "sdtName", "isCollection", "sdtModule", "dataType", "length" })
                if (p.TryGetValue(key, out var v) && v != null)
                    spec[key] = JToken.FromObject(v);
            if (!map.TryGetValue(objName, out var list))
                map[objName] = list = new List<JObject>();
            list.Add(spec);
        }

        // Revalida la sintaxis de cada bloque con el parser real. Solo si un bloque pasa se descartan
        // los errores de referencia de código (regla R5) de SU acción; el resto de los bloqueos
        // (duplicados, SDT inexistente, etc.) se conserva siempre.
        private static void FallbackSyntaxValidation(
            PreValidationResult result,
            List<CodeBlock> codeBlocks,
            Dictionary<string, List<JObject>> pendingVarsByObject,
            IGxToolsWrapper tools,
            SessionContext session)
        {
            foreach (var b in codeBlocks)
            {
                var actualPart = !string.IsNullOrWhiteSpace(b.PartName) ? b.PartName : "RulesPart";
                var args = new Dictionary<string, object>
                {
                    { "objectName", b.ObjectName },
                    { "objectType", b.ObjectType },
                    { "partName", actualPart },
                    { "code", b.Code }
                };
                if (pendingVarsByObject != null && pendingVarsByObject.TryGetValue(b.ObjectName, out var vars) && vars.Count > 0)
                    args["pendingVariables"] = new JArray(vars).ToString(Newtonsoft.Json.Formatting.None);

                try
                {
                    var r = tools.Invoke("validate_part_syntax", args, session);
                    if (r?.Success == true && r.Data != null)
                    {
                        var jo = JObject.FromObject(r.Data);
                        if (jo["isValid"]?.Value<bool>() == true)
                        {
                            int actionIndex = b.ActionIndex;
                            result.Errors.RemoveAll(e => e.IsBlocking && e.Rule == "R5" && e.ActionIndex == actionIndex);
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add(new PreValidationError
                    {
                        ActionIndex = b.ActionIndex, ToolName = "validate_part_syntax", Rule = "R5-syntax",
                        IsBlocking = false, IsInconclusive = true,
                        Issue = $"No se pudo revalidar la sintaxis ({ex.GetType().Name}: {ex.Message})."
                    });
                }
            }
        }

        /// <summary>
        /// Elimina comentarios GeneXus del codigo fuente antes de la validacion de referencias.
        /// Orden de aplicacion: primero bloque (/* */), luego linea (//).
        /// Esto garantiza que un // dentro de /* */ no sea tratado como comentario independiente.
        /// </summary>
        private static string StripComments(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return code;
            code = BlockCommentRx.Replace(code, "");
            code = LineCommentRx.Replace(code, "");
            return code;
        }

        private static string ExtractHunksContent(string hunksJson, PreValidationResult result, int idx)
        {
            if (string.IsNullOrWhiteSpace(hunksJson)) return "";
            try
            {
                var arr = JArray.Parse(hunksJson);
                var sb = new System.Text.StringBuilder();
                foreach (var hunk in arr)
                {
                    var content = hunk["content"]?.Value<string>();
                    if (!string.IsNullOrWhiteSpace(content))
                        sb.AppendLine(content);
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                // JSON malformado: no se trata el texto crudo como código; se informa y se omite el chequeo.
                result.Errors.Add(new PreValidationError
                {
                    ActionIndex = idx, ToolName = "suggest_code_hunks", Rule = "R5-hunks",
                    IsBlocking = false, IsInconclusive = true,
                    Issue = $"No se pudo verificar el código de los hunks: JSON malformado ({ex.Message})."
                });
                return "";
            }
        }
    }
}
