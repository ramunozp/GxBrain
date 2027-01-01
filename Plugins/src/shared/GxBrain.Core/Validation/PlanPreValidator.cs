using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Core.Validation
{
    public static class PlanPreValidator
    {
        public static PreValidationResult Validate(
            List<ToolCallEntry> actions,
            IGxToolsWrapper toolsWrapper,
            SessionContext session)
        {
            var result = new PreValidationResult();
            if (actions == null || actions.Count == 0) return result;

            // Pre-pasada: qué atributos y objetos CREA este mismo plan. Las verificaciones de código
            // (Default/NoAccept, For Each, funciones) deben contar el estado FUTURO del plan, no solo
            // la KB actual — si no, rechazan referencias a algo que el plan crea antes de usarlo.
            // Se calcula antes del bucle para ser independiente del orden de las acciones.
            var planAttrs = CollectPlanAttributes(actions);
            var planObjects = CollectPlanObjects(actions);
            // Atributos que el plan DEFINE (con tipo): la clave automática de cada Transaction/BC nueva y los
            // que llegan con dataType. Usarlos después en otra transacción sin dataType es una referencia
            // válida, no un atributo nuevo sin tipo.
            var planDefinedAttrs = CollectPlanDefinedAttributes(actions);
            planAttrs.UnionWith(planDefinedAttrs); // subtipos del plan también valen como referencia en código

            var knownObjectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var knownAttributeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var declaredVars = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var codeBlocks = new List<CodeBlock>();
            // Nombres que acciones anteriores liberan (borrado/renombre): recrearlos no es un duplicado.
            var freedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        if (objName == null || !freedNames.Contains(objName))
                            CheckCreateObject(result, i, toolsWrapper, session, objName, objType);
                        if (!string.IsNullOrWhiteSpace(objName))
                            knownObjectNames.Add(objName);
                        break;

                    case "add_transaction_attribute":
                        var attrName = SafeStr(p, "attributeName");
                        CheckAutoPk(result, i, objName, attrName, p);
                        CheckMissingDataType(result, i, toolsWrapper, session, objName, attrName, p, planDefinedAttrs);
                        // El mismo atributo en transacciones distintas es normal en GeneXus (clave en una,
                        // referencia en otra): solo es duplicado si se repite en el MISMO nivel.
                        var attrKey = (objName ?? "") + "|" + (SafeStr(p, "levelIndex") ?? "0") + "|" + (attrName ?? "");
                        CheckDuplicateAttribute(result, i, attrName, attrKey, knownAttributeNames);
                        if (!string.IsNullOrWhiteSpace(attrName))
                            knownAttributeNames.Add(attrKey);
                        break;

                    case "remove_variable":
                    case "delete_variable":
                        var removedVar = SafeStr(p, "variableName") ?? SafeStr(p, "name");
                        if (removedVar != null && declaredVars.TryGetValue(objName ?? "", out var declared))
                            declared.Remove(removedVar);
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
                        CodeReferenceRule.Check(result, i, a.Tool, hunksCode, toolsWrapper, session, planAttrs, planObjects);
                        if (!string.IsNullOrWhiteSpace(hunksCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = partName, Code = hunksCode });
                        break;

                    // Contratos reales de las tools: add_rule → "rule"; add_event → "eventName" + "eventCode";
                    // set_part_content → "partName" + "content".
                    case "add_rule":
                        var ruleCode = SafeStr(p, "rule") ?? "";
                        CodeReferenceRule.Check(result, i, a.Tool, ruleCode, toolsWrapper, session, planAttrs, planObjects);
                        if (!string.IsNullOrWhiteSpace(ruleCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = "RulesPart", Code = ruleCode });
                        break;

                    case "add_event":
                        var evtName = SafeStr(p, "eventName");
                        var evtCode = SafeStr(p, "eventCode") ?? "";
                        CodeReferenceRule.Check(result, i, a.Tool, evtCode, toolsWrapper, session, planAttrs, planObjects);
                        if (!string.IsNullOrWhiteSpace(evtCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = "EventsPart", Code = WrapEvent(evtName, evtCode) });
                        break;

                    case "set_part_content":
                        var partCode = SafeStr(p, "content") ?? "";
                        CodeReferenceRule.Check(result, i, a.Tool, partCode, toolsWrapper, session, planAttrs, planObjects);
                        if (!string.IsNullOrWhiteSpace(partCode) && !string.IsNullOrWhiteSpace(objName))
                            codeBlocks.Add(new CodeBlock { ActionIndex = i, ObjectName = objName, ObjectType = objType, PartName = partName, Code = partCode });
                        break;

                    case "remove_transaction_attribute":
                        var remAttrName = SafeStr(p, "attributeName");
                        CheckAutoPkRemove(result, i, objName, remAttrName);
                        // Quitar y volver a agregar (ej. para moverlo) no es un duplicado.
                        knownAttributeNames.RemoveWhere(k => k.StartsWith((objName ?? "") + "|", StringComparison.OrdinalIgnoreCase)
                            && k.EndsWith("|" + remAttrName, StringComparison.OrdinalIgnoreCase));
                        break;

                    case "delete_object":
                        if (objName == null || !planObjects.Contains(objName))
                            CheckDeleteObject(result, i, toolsWrapper, session, objName);
                        AddIf(freedNames, objName);
                        break;

                    case "rename_object":
                        AddIf(freedNames, objName);
                        break;

                    case "add_sdt_item":
                    case "add_sdt_level":
                        // El SDT puede crearlo este mismo plan (todavía no está en la KB).
                        if (objName == null || !planObjects.Contains(objName))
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
            IGxToolsWrapper tools, SessionContext session, string objName, string objType)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            // Con tipo, igual que la tool: GeneXus admite el mismo nombre en tipos distintos (SDT, Domain...).
            var ex = ExistenceProbe.ObjectExists(tools, session, objName, objType);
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
        // Si la acción trae tipo, largo o decimales, NO se descarta: es la forma de fijar el tipo de esa clave (la
        // que GeneXus crea sola queda con el tipo por omisión). Descartarla dejaba la clave en Numeric(4).
        private static void CheckAutoPk(PreValidationResult result, int idx, string objName, string attrName, Dictionary<string, object> p)
        {
            if (string.IsNullOrWhiteSpace(objName) || string.IsNullOrWhiteSpace(attrName)) return;
            if (!string.Equals(attrName, objName + "Id", StringComparison.OrdinalIgnoreCase)) return;
            if (!string.IsNullOrWhiteSpace(SafeStr(p, "dataType")) || !string.IsNullOrWhiteSpace(SafeStr(p, "length"))
                || !string.IsNullOrWhiteSpace(SafeStr(p, "decimals"))) return;
            result.ActionsToStrip.Add(idx);
            result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Rule = "R1", Issue = $"'{attrName}' es la clave primaria auto-generada de '{objName}' — GeneXus la crea sola al guardar. Acción descartada automáticamente, el resto del plan sigue.", IsBlocking = false });
        }

        // R2: atributo nuevo sin dataType
        private static void CheckMissingDataType(PreValidationResult result, int idx,
            IGxToolsWrapper tools, SessionContext session, string objName, string attrName,
            Dictionary<string, object> p, HashSet<string> planDefinedAttrs)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (p.ContainsKey("dataType") && !string.IsNullOrWhiteSpace(SafeStr(p, "dataType"))) return;
            if (planDefinedAttrs != null && planDefinedAttrs.Contains(attrName)) return;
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

        // R3: atributo duplicado en la misma transacción del plan (known guarda "transacción|atributo")
        private static void CheckDuplicateAttribute(PreValidationResult result, int idx,
            string attrName, string attrKey, HashSet<string> known)
        {
            if (string.IsNullOrWhiteSpace(attrName)) return;
            if (known.Contains(attrKey))
                result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = "add_transaction_attribute", Rule = "R3", Issue = $"El atributo '{attrName}' ya se agrega a la misma transacción en otra acción del plan — duplicado. Quítalo de una de las dos.", IsBlocking = true });
        }

        // Atributos con tipo definido por el plan: clave automática de Transaction/BC nueva, atributos
        // agregados con dataType y claves de nivel (add_transaction_level lleva su propio tipo).
        private static HashSet<string> CollectPlanDefinedAttributes(List<ToolCallEntry> actions)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Tool == null) continue;
                var p = a.Parameters ?? new Dictionary<string, object>();
                switch (a.Tool.ToLowerInvariant())
                {
                    case "add_transaction_attribute":
                        if (!string.IsNullOrWhiteSpace(SafeStr(p, "dataType")))
                            AddIf(set, SafeStr(p, "attributeName"));
                        break;
                    // Un subtipo toma el tipo de su supertipo: create_subtype_group ("Subtipo:Supertipo, ...")
                    // y add_subtype (subtypeName) lo definen.
                    case "create_subtype_group":
                        foreach (var spec in (SafeStr(p, "subtypes") ?? "").Split(','))
                        {
                            var colon = spec.IndexOf(':');
                            if (colon > 0) AddIf(set, spec.Substring(0, colon).Trim());
                        }
                        break;
                    case "add_subtype":
                        AddIf(set, SafeStr(p, "subtypeName")?.Trim());
                        break;
                    // Un renombre conserva el tipo: el nombre nuevo ya queda definido.
                    case "rename_object":
                        AddIf(set, SafeStr(p, "newName"));
                        break;
                    case "add_transaction_level":
                        AddIf(set, SafeStr(p, "keyAttributeName"));
                        break;
                    case "create_object":
                        var t = SafeStr(p, "objectType") ?? SafeStr(p, "type");
                        var n = SafeStr(p, "objectName");
                        if (!string.IsNullOrWhiteSpace(n)
                            && (string.Equals(t, "Transaction", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(t, "BC", StringComparison.OrdinalIgnoreCase)))
                            AddIf(set, n + "Id");
                        break;
                }
            }
            return set;
        }

        // Atributos que el plan agrega o crea: add_transaction_attribute (attributeName),
        // add_transaction_level (keyAttributeName) y la PK automática "{Trn}Id" de cada Transaction/BC nueva.
        private static HashSet<string> CollectPlanAttributes(List<ToolCallEntry> actions)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Tool == null) continue;
                var p = a.Parameters ?? new Dictionary<string, object>();
                switch (a.Tool.ToLowerInvariant())
                {
                    case "add_transaction_attribute":
                        AddIf(set, SafeStr(p, "attributeName"));
                        break;
                    case "add_transaction_level":
                        AddIf(set, SafeStr(p, "keyAttributeName"));
                        break;
                    case "create_object":
                        var t = SafeStr(p, "objectType") ?? SafeStr(p, "type");
                        var n = SafeStr(p, "objectName");
                        if (!string.IsNullOrWhiteSpace(n)
                            && (string.Equals(t, "Transaction", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(t, "BC", StringComparison.OrdinalIgnoreCase)))
                            AddIf(set, n + "Id");
                        break;
                }
            }
            return set;
        }

        // Objetos que el plan crea (create_object): sirven para no rechazar un For Each o una
        // llamada a procedimiento sobre algo que el mismo plan está creando.
        private static HashSet<string> CollectPlanObjects(List<ToolCallEntry> actions)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Tool == null) continue;
                var p = a.Parameters ?? new Dictionary<string, object>();
                if (a.Tool.Equals("create_object", StringComparison.OrdinalIgnoreCase))
                    AddIf(set, SafeStr(p, "objectName"));
                else if (a.Tool.Equals("rename_object", StringComparison.OrdinalIgnoreCase))
                    AddIf(set, SafeStr(p, "newName"));
            }
            return set;
        }

        private static void AddIf(HashSet<string> set, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) set.Add(value);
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
        internal static void AddUnverified(PreValidationResult result, int idx, string toolName, string rule, string what, string reason)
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
