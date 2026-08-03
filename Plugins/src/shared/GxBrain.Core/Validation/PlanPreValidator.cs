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
            var codeBlocks = new List<(int ActionIndex, string ObjectName, string ObjectType, string PartName, string Code)>();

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

                    case "add_variable":
                        var varName = SafeStr(p, "variableName") ?? SafeStr(p, "name");
                        if (!string.IsNullOrWhiteSpace(varName))
                        {
                            var objKey = objName ?? "";
                            if (!declaredVars.ContainsKey(objKey))
                                declaredVars[objKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            if (!declaredVars[objKey].Add(varName))
                                result.Errors.Add(new PreValidationError { ActionIndex = i, ToolName = "add_variable", Issue = $"Variable '&{varName}' ya fue declarada en este mismo plan para '{objName}' — duplicada.", IsBlocking = true });
                        }
                        break;

                    case "suggest_code_hunks":
                        var hunksJson = SafeStr(p, "hunks");
                        var hunksCode = ExtractHunksContent(hunksJson);
                        CheckCodeReferences(result, i, a.Tool, objName, hunksCode, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(hunksCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add((i, objName, objType, partName, hunksCode));
                        break;

                    case "add_rule":
                    case "add_event":
                    case "set_part_content":
                        var code = SafeStr(p, "content") ?? SafeStr(p, "rules") ?? "";
                        CheckCodeReferences(result, i, a.Tool, objName, code, toolsWrapper, session);
                        if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add((i, objName, objType, partName, code));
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
                FallbackSyntaxValidation(result, codeBlocks, toolsWrapper, session);
            }

            return result;
        }

        // R4: create_object — ¿ya existe?
        private static void CheckCreateObject(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            if (ObjectExists(tools, session, objName))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "create_object", Issue = $"El objeto '{objName}' ya existe en la KB. Si querés modificarlo, usá las tools de modificación (add_transaction_attribute, set_part_content, etc.).", IsBlocking = true });
        }

        // R0: PK auto-generada — no removerla (es inmutable). Patrón 100% determinístico (nunca hay
        // un caso legítimo, ver comentario en PreValidationResult.ActionsToStrip) — se descarta la
        // acción en silencio en vez de rechazar todo el plan (pedido explícito del usuario, 2026-07-29).
        private static void CheckAutoPkRemove(PreValidationResult result, int idx, string objName, string attrName)
        {
            if (string.IsNullOrWhiteSpace(objName) || string.IsNullOrWhiteSpace(attrName)) return;
            if (!string.Equals(attrName, objName + "Id", StringComparison.OrdinalIgnoreCase)) return;
            result.ActionsToStrip.Add(idx);
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "remove_transaction_attribute", Issue = $"'{attrName}' es la clave primaria auto-generada de '{objName}' — no se puede remover. Acción descartada automáticamente, el resto del plan sigue.", IsBlocking = false });
        }

        // R1: PK auto-generada — no agregarla manualmente. Mismo criterio que R0: patrón
        // determinístico, se descarta la acción puntual en vez de rechazar todo el plan.
        private static void CheckAutoPk(PreValidationResult result, int idx, string objName, string attrName)
        {
            if (string.IsNullOrWhiteSpace(objName) || string.IsNullOrWhiteSpace(attrName)) return;
            if (!string.Equals(attrName, objName + "Id", StringComparison.OrdinalIgnoreCase)) return;
            result.ActionsToStrip.Add(idx);
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Issue = $"'{attrName}' es la clave primaria auto-generada de '{objName}' — GeneXus la crea sola al guardar. Acción descartada automáticamente, el resto del plan sigue.", IsBlocking = false });
        }

        // R2: atributo nuevo sin dataType
        private static void CheckMissingDataType(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName, string attrName,
            Dictionary<string, object> p)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (p.ContainsKey("dataType") && !string.IsNullOrWhiteSpace(SafeStr(p, "dataType"))) return;
            if (AttributeExists(tools, session, attrName)) return;
            // Atributo no existe como global y no tiene dataType → no se puede crear
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Issue = $"El atributo '{attrName}' no existe en la KB y no especificaste dataType. Agregá 'dataType' (ej: 'Numeric' o 'VarChar') y 'length' si es VarChar.", IsBlocking = true });
        }

        // R3: atributo duplicado en el mismo plan
        private static void CheckDuplicateAttribute(PreValidationResult result, int idx,
            string attrName, HashSet<string> known)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (known.Contains(attrName))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Issue = $"El atributo '{attrName}' ya aparece en otra acción del mismo plan — duplicado. Quitalo de una de las dos.", IsBlocking = true });
        }

        // R5: referencias a identificadores en código (reglas/eventos)
        private static void CheckCodeReferences(PreValidationResult result, int idx,
            string toolName, string objName, string code,
            IGxToolsWrapper tools, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            code = StripComments(code);

            foreach (Match m in NoAcceptRx.Matches(code))
            {
                var id = m.Groups[1].Value;
                if (!string.IsNullOrWhiteSpace(id) && !AttributeOrIdExists(tools, session, id))
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Issue = $"'{id}' en NoAccept no existe como atributo global ni como PK de una transacción.", IsBlocking = true });
            }
            foreach (Match m in DefaultRx.Matches(code))
            {
                var id = m.Groups[1].Value;
                if (!string.IsNullOrWhiteSpace(id) && !AttributeOrIdExists(tools, session, id))
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Issue = $"'{id}' en Default no existe como atributo global ni como PK de una transacción.", IsBlocking = true });
            }
            foreach (Match m in ForEachRx.Matches(code))
            {
                var id = m.Groups[1].Value;
                if (!string.IsNullOrWhiteSpace(id) && !ObjectExists(tools, session, id) && !id.StartsWith("&", StringComparison.Ordinal))
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Issue = $"La tabla/transacción '{id}' en For Each no existe en la KB.", IsBlocking = true });
            }
            foreach (Match m in FunctionRx.Matches(code))
            {
                var func = m.Groups[1].Value;
                if (string.IsNullOrWhiteSpace(func) || IsGeneXusKeyword(func)) continue;
                if (!ObjectExists(tools, session, func) && !AttributeOrIdExists(tools, session, func) && !func.StartsWith("&", StringComparison.Ordinal))
                    result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Issue = $"La función/procedimiento '{func}' no existe en la KB.", IsBlocking = true });
            }
            foreach (Match m in VariableRx.Matches(code))
            {
                var v = m.Groups[1].Value;
                if (string.IsNullOrWhiteSpace(v) || IsGeneXusKeyword(v)) continue;
                // Las variables se validan contra el plan actual (no contra KB)
                // Este check es solo informativo — no bloqueante
            }
        }

        // R7: delete_object — ¿existe?
        private static void CheckDeleteObject(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            if (!ObjectExists(tools, session, objName))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "delete_object", Issue = $"El objeto '{objName}' no existe en la KB — no hay nada que borrar.", IsBlocking = false });
        }

        // R8: SDT — ¿existe el SDT?
        private static void CheckSdtExists(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName, string objType)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            if (!ObjectExists(tools, session, objName))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_sdt_item", Issue = $"El objeto '{objName}' no existe en la KB. Creá el SDT primero con create_object.", IsBlocking = true });
        }

        // ── Helpers de existencia ─────────────────────────────────

        private static bool ObjectExists(IGxToolsWrapper tools, SessionContext session, string name)
        {
            try
            {
                var r = tools.Invoke("check_object_exists",
                    new Dictionary<string, object> { { "objectName", name } }, session);
                if (r?.Success == true && r.Data != null)
                {
                    var jo = JObject.FromObject(r.Data);
                    return jo["exists"]?.Value<bool>() == true;
                }
            }
            catch { }
            return false;
        }

        private static bool AttributeExists(IGxToolsWrapper tools, SessionContext session, string name)
        {
            // Atributo global se busca como "Attribute:Nombre"
            return ObjectExists(tools, session, name);
        }

        // Verifica si un nombre existe como atributo global O como PK implícita de alguna transacción
        private static bool AttributeOrIdExists(IGxToolsWrapper tools, SessionContext session, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (AttributeExists(tools, session, name)) return true;
            // Si termina en "Id", puede ser PK de Transaction
            if (name.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && name.Length > 2)
            {
                var txName = name.Substring(0, name.Length - 2);
                if (ObjectExists(tools, session, txName)) return true;
            }
            // Buscar directamente como objeto cualquiera (puede ser Procedure, etc.)
            return ObjectExists(tools, session, name);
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

        private static void FallbackSyntaxValidation(
            PreValidationResult result,
            List<(int ActionIndex, string ObjectName, string ObjectType, string PartName, string Code)> codeBlocks,
            IGxToolsWrapper tools,
            SessionContext session)
        {
            foreach (var (idx, objName, objType, partName, code) in codeBlocks)
            {
                var actualPart = !string.IsNullOrWhiteSpace(partName) ? partName : "RulesPart";
                try
                {
                    var r = tools.Invoke("validate_part_syntax",
                        new Dictionary<string, object>
                        {
                            { "objectName", objName },
                            { "objectType", objType },
                            { "partName", actualPart },
                            { "content", code }
                        }, session);
                    if (r?.Success == true && r.Data != null)
                    {
                        var jo = Newtonsoft.Json.Linq.JObject.FromObject(r.Data);
                        if (jo["isValid"]?.Value<bool>() == true)
                            continue;
                    }
                }
                catch { }
                return;
            }
            result.Errors.RemoveAll(e => e.IsBlocking);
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

        private static string ExtractHunksContent(string hunksJson)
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
            catch { return hunksJson; }
        }
    }
}
