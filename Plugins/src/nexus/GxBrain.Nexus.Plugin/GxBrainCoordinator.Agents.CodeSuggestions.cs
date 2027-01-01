using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // ── Regla global: "los agentes proponen, el usuario decide" ─────────────────────────────
        // Ningún agente aplica código activo, nunca — ni sobre un objeto existente ni sobre uno que
        // este mismo plan crea. Toda 'action' que escriba código (set_part_content/add_rule/
        // add_event) se convierte aquí: el código propuesto queda como comentario, atribuido al
        // agente, y el código activo original (si lo había) NO se toca. create_object y demás
        // acciones no-código (add_variable, etc.) pasan sin cambios — la regla es sobre CÓDIGO.
        private const string AgentSuggestionTag = "GxBrain Agente:";

        // Tools de escritura full-rewrite (exigen la part ENTERA) — nunca se ofrecen a un agente de
        // fondo (ver AgentWriteTools): obligan al LLM a retranscribir código que no le interesa, lo
        // que produce dos problemas del mismo origen (bug real, 2026-07-21): duplicación del archivo
        // completo comentado debajo del original, y corrupción de literales al retranscribir texto
        // largo "sin cambiar nada". suggest_code_hunks (CodeHunkApplier) las reemplaza para este caso:
        // ancla a texto exacto existente y solo toca lo pedido, sin retranscribir el resto.
        private static readonly HashSet<string> AgentFullRewriteTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "set_part_content", "add_rule", "add_event"
        };

        // Tools que, DESPUÉS de pasar por ConvertAgentActionsToCommentedSuggestions, quedan
        // garantizadas inertes (código como comentario atribuido, nunca activo) — las únicas dos
        // formas de escritura de código que le llegan a un agente ("set_part_content" es el nombre
        // que toma el resultado convertido de set_part_content/add_rule/add_event; "suggest_code_hunks"
        // ya es inerte de por sí, CodeHunkApplier nunca toca código activo). Cualquier otra tool en el
        // plan final (add_transaction_attribute, add_variable, create_object, delete_object, etc.) es
        // un cambio ESTRUCTURAL real — no existe una versión "comentada" de agregar/borrar un
        // atributo, así que esas SIEMPRE requieren aprobación explícita del usuario (ver RunAgentCore,
        // pedido explícito del usuario 2026-07-22: gap real donde estas tools se aplicaban directo,
        // sin pedir nada, pese a que la documentación del plugin decía que ningún agente aplica
        // cambios reales sin aprobación).
        private static readonly HashSet<string> AgentSafeAfterConversionTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "set_part_content", "suggest_code_hunks"
        };

        // Subconjunto de _writeTools que se ofrece a un agente de fondo: todo el catálogo de
        // escritura MENOS las tools full-rewrite (ver AgentFullRewriteTools) — un agente
        // estructuralmente no puede pedir set_part_content/add_rule/add_event, no depende de que su
        // .md "se porte bien".
        // Instrucciones de MECÁNICA (qué tool usar y cómo) para un agente con permiso de escritura —
        // se inyectan SIEMPRE en código, nunca dependen de que el .md del agente las mencione. Un
        // agente lo escribe un humano en lenguaje de negocio ("agrega X si pasa Y") y no tiene por
        // qué conocer nombres de tools internas de GxBrain — pedido explícito del usuario
        // (2026-07-22). Mismo criterio que el harness de alcance (ChangesExistingLines): lo mecánico
        // vive en código/harness, lo de negocio vive en el .md.
        private const string AgentWriteMechanicsInstructions =
            "Para proponer cualquier cambio de código (agregar, reemplazar o eliminar), usa SIEMPRE " +
            "la tool suggest_code_hunks — es la única forma de proponer código que tienes, nunca " +
            "set_part_content/add_rule/add_event. Parámetros: objectName, objectType, partName " +
            "(SourcePart/RulesPart/EventsPart), y hunks: un array JSON (como STRING) de objetos " +
            "{\"op\": \"insert_after\"|\"insert_before\"|\"replace\"|\"delete\", \"anchor\": \"texto " +
            "EXACTO de una o más líneas que YA existen en la part — cópialo literal, no lo reescribas " +
            "de memoria\", \"content\": \"código nuevo (vacío en delete)\"}. insert_after/insert_before " +
            "agregan Content comentado junto al anchor sin tocarlo; replace/delete dejan el anchor " +
            "activo intacto y agregan una nota comentada al lado — nunca reescribas la part entera ni " +
            "reproduzcas código que no estás cambiando.\n\n";

        // Variante cuando el agente tiene commented: false — el código debe quedar ACTIVO.
        // Las tools varían según el tipo de cambio; el LLM elige la correcta según contexto.
        private const string AgentWriteMechanicsActiveInstructions =
            "Para código ACTIVO (commented: false), elige la tool según lo que necesites:\n" +
            "- Agregar REGLA nueva: usa add_rule (Transaction, WebPanel, Panel).\n" +
            "- Agregar EVENTO nuevo: usa add_event (Transaction, WebPanel, Panel, Procedure).\n" +
            "- Modificar o eliminar reglas/eventos existentes: lee la part completa con " +
            "get_rules_part o get_events_part, haz tus cambios sobre el texto, y reescríbela " +
            "completa con set_part_content (objectName, objectType, partName, content).\n" +
            "- Modificar CÓDIGO FUENTE: lee con get_source_part, edita, reescribe completo con " +
            "set_part_content.\n" +
            "- NUNCA uses suggest_code_hunks (inserta código comentado, y aquí debe ser activo).\n" +
            "IMPORTANTE: sea cual sea la tool que uses, solo modifica lo necesario. El resto del " +
            "contenido debe quedar IDÉNTICO a como lo leíste — no reescribas, no reformatees, " +
            "no cambies indentación de líneas que no estás tocando.\n\n";

        private List<string> AgentWriteTools(bool forActiveCode = false)
        {
            if (forActiveCode)
            {
                // Cuando commented: false, el agente produce código ACTIVO.
                // Incluye TODAS las tools de escritura (_writeTools completas) — set_part_content,
                // add_rule, add_event están en _writeTools y son necesarias para código activo.
                // NO se agrega suggest_code_hunks (siempre inserta comentado, incompatible).
                return (_writeTools ?? new List<string>()).ToList();
            }
            else
            {
                var result = (_writeTools ?? new List<string>())
                    .Where(t => !AgentFullRewriteTools.Contains(t)).ToList();
                // suggest_code_hunks está excluido de _writeTools (BuildToolLists, exclusivo de chat) —
                // se agrega aquí porque es la ÚNICA vía de escritura de código que un agente de fondo
                // tiene permitida en modo comentado.
                result.Add("suggest_code_hunks");
                return result;
            }
        }

        // Fix Problema 3 (corrida 2026-07-23_222309): antes el encabezado se decidía SOLO por
        // actions.Count == 0 ("sin cambios que proponer"), mientras el cuerpo mostraba
        // resp.Explanation tal cual, sin cruzar ambos criterios — si el modelo narraba una propuesta
        // en texto libre sin emitir la acción estructurada correspondiente, encabezado y cuerpo se
        // contradecían. En este punto (después de que flush.Applied/flush.Attempted ya retornaron
        // antes) la señal confiable es "no se generó un cambio APLICABLE" — el encabezado se ancla
        // siempre a esa verdad de terreno, nunca a "sin cambios" a secas cuando el cuerpo trae una
        // observación sustantiva. Genérico: vive en el bloque común de RunAgentCore, aplica a
        // cualquier agente.

        private void WriteAgentDocumentation(AgentDefinition agent, string objName, string objType,
            List<ToolCallEntry> actions, string explanation)
        {
            if (!IsSessionAllowed()) { Log.Warn($"[Login] Documentación del agente '{agent.Name}' no escrita: no hay sesión de GitHub."); return; }
            if (_toolsWrapper == null || string.IsNullOrWhiteSpace(objName)) return;
            if (actions == null || actions.Count == 0) return;
            try
            {
                var ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"--- GxBrain Agente: {agent.Name} [{ts}] ---");
                sb.Append("Acción: ");
                var cleanExpl = !string.IsNullOrWhiteSpace(explanation)
                    ? explanation.Replace("<br>", " ").Replace("<b>", "").Replace("</b>", "").Replace("<code>", "").Replace("</code>", "")
                    : "Cambios automáticos";
                sb.AppendLine(cleanExpl.Length > 200 ? cleanExpl.Substring(0, 197) + "..." : cleanExpl);
                sb.AppendLine("Cambios realizados:");
                foreach (var a in actions)
                {
                    var tool = a?.Tool ?? "?";
                    var attr = a?.Parameters?.TryGetValue("attributeName", out var an) == true ? an?.ToString() : null;
                    var varname = a?.Parameters?.TryGetValue("variableName", out var vn) == true ? vn?.ToString() : null;
                    var part = a?.Parameters?.TryGetValue("partName", out var pn) == true ? pn?.ToString() : null;
                    var createdObj = tool == "create_object" ? (a?.Parameters?.TryGetValue("objectName", out var co) == true ? co?.ToString() : null) : null;

                    if (!string.IsNullOrWhiteSpace(attr))
                        sb.AppendLine($"  • {tool}: {attr}");
                    else if (!string.IsNullOrWhiteSpace(varname))
                        sb.AppendLine($"  • {tool}: &{varname}");
                    else if (!string.IsNullOrWhiteSpace(part))
                        sb.AppendLine($"  • {tool}: {part}");
                    else if (!string.IsNullOrWhiteSpace(createdObj))
                    {
                        var t = a?.Parameters?.TryGetValue("objectType", out var ot) == true ? ot?.ToString() : "?";
                        sb.AppendLine($"  • {tool}: {createdObj} ({t})");
                    }
                    else
                        sb.AppendLine($"  • {tool}");
                }
                sb.AppendLine($"Motivo: Agente autónomo '{agent.Name}' ({agent.Trigger}).");

                // Issue #4: DocumentationPart está soportado por get_part_content/set_part_content (SDK
                // verificado). Se revisa Success de AMBAS llamadas: un error de lectura NO se confunde con
                // "documentación vacía" (si no se pudo leer, no se escribe — se perdería lo existente).
                string existingDoc = "";
                var getResult = _toolsWrapper.Invoke("get_part_content",
                    new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType ?? "" }, { "partName", GxPart.Documentation } }, _session);
                if (getResult == null || !getResult.Success)
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': historial no persistido en {objType}:{objName} — no se pudo leer DocumentationPart: {getResult?.Error ?? "sin respuesta"}");
                    return;
                }
                if (getResult.Data != null)
                {
                    var jo = Newtonsoft.Json.Linq.JObject.FromObject(getResult.Data);
                    existingDoc = jo["content"]?.ToString() ?? "";
                }

                // Preserva lo existente: la entrada nueva va arriba, lo anterior queda intacto debajo.
                var newDoc = string.IsNullOrWhiteSpace(existingDoc)
                    ? sb.ToString().Trim()
                    : sb.ToString().Trim() + "\n\n" + existingDoc.Trim();

                if (IsAgentReadOnly())
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': historial no escrito en {objType}:{objName}: solo lectura.");
                    return;
                }
                var setResult = _toolsWrapper.Invoke("set_part_content",
                    new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType ?? "" }, { "partName", GxPart.Documentation }, { "content", newDoc } }, _session);
                if (setResult == null || !setResult.Success)
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': historial no persistido en {objType}:{objName} — falló la escritura de DocumentationPart: {setResult?.Error ?? "sin respuesta"}");
                    return;
                }

                Log.Info($"[GxBrain] Agente '{agent.Name}': documentación escrita en DocumentationPart de {objType}:{objName}.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo escribir documentación en {objType}:{objName}: {ex.Message}");
            }
        }

        // Issue #9: cabecero y cuerpo salen del resultado REAL por acción del flush — nunca se promete
        // un efecto que no se confirmó. Casos: solo comentadas, solo activas/estructurales, mixto,
        // solo duplicadas, rechazadas con su causa, reencoladas por concurrencia.
        private (string header, string body) BuildAgentFlushCard(AgentDefinition agent, string objType, string objName,
            AgentFlushResult flush, string explanation)
        {
            var applied  = flush.ActionsWith(AgentActionOutcome.Applied);
            var noOps    = flush.ActionsWith(AgentActionOutcome.NoOp);
            var failed   = flush.Results.Where(r => r.Outcome == AgentActionOutcome.Failed).ToList();
            var requeued = flush.Results.Where(r => r.Outcome == AgentActionOutcome.Requeued).ToList();

            // "Comentada" = la acción se insertó como comentario atribuido al agente (no ejecuta nada).
            // Con commented: false esas mismas tools se aplican ACTIVAS.
            int commented = agent.Commented
                ? applied.Count(a => AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty))
                : 0;
            int active = applied.Count - commented;

            var body = new List<string>();
            string header;

            if (applied.Count > 0)
            {
                if (active == 0)
                {
                    header = $"dejé {(commented == 1 ? "una sugerencia comentada" : commented + " sugerencias comentadas")} en {objType}:{objName} para que la revises";
                    body.Add("No se activó nada: es solo un comentario atribuido a mí. Aplícala a mano si corresponde.");
                }
                else if (commented == 0)
                {
                    header = $"apliqué {active} cambio(s) en {objType}:{objName}";
                    body.Add("Cambios aplicados en la KB: " + string.Join(", ", applied.Select(DescribeAppliedAction)) + ".");
                }
                else
                {
                    header = $"apliqué {active} cambio(s) y dejé {commented} sugerencia(s) comentada(s) en {objType}:{objName}";
                    body.Add("Cambios aplicados en la KB: " +
                        string.Join(", ", applied.Where(a => !(agent.Commented && AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty))).Select(DescribeAppliedAction)) + ".");
                    body.Add($"Las {commented} sugerencia(s) de código quedaron como comentario atribuido a mí: no se activó ese código, aplícalo a mano si corresponde.");
                }
            }
            else if (failed.Count > 0)
            {
                header = $"la propuesta para {objType}:{objName} no pasó la validación — la descarté";
            }
            else if (requeued.Count > 0)
            {
                header = $"no pude procesar la propuesta para {objType}:{objName} ahora";
                body.Add("Había otra corrección en curso; la propuesta quedó en cola y se procesará en el próximo ciclo. No se aplicó nada todavía.");
            }
            else
            {
                header = $"revisé {objType}:{objName} — sin novedad";
                body.Add("La sugerencia que iba a dejar ya estaba aplicada, no hay nada nuevo.");
            }

            if (noOps.Count > 0 && applied.Count > 0)
                body.Add($"{noOps.Count} acción(es) más ya estaban aplicadas y no se repitieron.");
            if (failed.Count > 0)
            {
                var reasons = failed.Select(r => r.Reason).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct();
                body.Add((applied.Count > 0 ? "No se aplicó: " : "") + string.Join("<br>", reasons));
            }
            if (requeued.Count > 0 && applied.Count > 0)
                body.Add($"{requeued.Count} acción(es) quedaron en cola por otro proceso en curso; no se aplicaron todavía.");
            if (!string.IsNullOrWhiteSpace(explanation))
                body.Add(explanation);

            return (header, string.Join("<br><br>", body));
        }

        private static string DescribeAppliedAction(ToolCallEntry a)
        {
            var tool = a?.Tool ?? "?";
            string P(string k) => a?.Parameters != null && a.Parameters.TryGetValue(k, out var v) ? v?.ToString() : null;
            var target = P("attributeName") ?? (P("variableName") != null ? "&" + P("variableName") : null)
                ?? P("partName") ?? P("objectName");
            return string.IsNullOrWhiteSpace(target) ? tool : $"{tool} ({target})";
        }

        private (string header, string body) BuildNoActionableChangeCard(AgentDefinition agent, string objType, string objName, string explanation)
        {
            var trimmed = explanation?.Trim();
            bool hasNarrative = !string.IsNullOrEmpty(trimmed) && trimmed.Length >= 20;

            if (!hasNarrative)
                return ($"revisé {objType}:{objName} — sin cambios que proponer", "Sin detalle adicional.");

            // Observabilidad (no cambia la UX que ve el usuario): si el texto usa lenguaje típico de
            // propuesta pero no vino acompañado de una acción estructurada, el modelo probablemente
            // "alucinó" haber propuesto algo — ayuda a diagnosticar ese patrón.
            if (LooksLikeUnstructuredProposal(trimmed))
                Log.Warn($"[GxBrain] Agente '{agent.Name}': narró una propuesta para {objType}:{objName} sin emitir la acción estructurada correspondiente (actions vacío).");

            return ($"revisé {objType}:{objName} — sin un cambio aplicable para proponer",
                $"El agente no generó un cambio concreto para aplicar. Observación del agente:<br><br>{trimmed}");
        }

        private static readonly string[] AgentProposalVerbs =
        {
            "propongo", "agrego", "agregar", "modifico", "modificar", "sugiero", "sugerir", "cambio", "cambiar", "reemplazo", "reemplazar"
        };

        private static bool LooksLikeUnstructuredProposal(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var verb in AgentProposalVerbs)
                if (text.IndexOf(verb, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        // Fix Problema 2 (corrida 2026-07-23_222309): valida el código propuesto por el agente COMO
        // SI estuviera descomentado (activo) ANTES de comentarlo. Causa raíz confirmada: el código
        // llega SIEMPRE comentado al único chequeo disponible en el camino legado (obj.Save() en
        // SetPartContentTool), y suggest_code_hunks no tiene NINGÚN validador en absoluto — el
        // parser de GeneXus nunca ve una sentencia real que validar. Corre ANTES de
        // ConvertAgentActionsToCommentedSuggestions: solo lo que pasa la validación sigue el resto
        // del pipeline (harness de alcance, IsObjectDirty, ValidateAndCorrect) sin cambios.
        //
        // Paso 1 (AgentCodeDomainValidator, texto puro): siempre corre, no requiere el objeto en la
        // KB. Paso 2 (validate_part_syntax, parser real): solo si el objeto YA existe en la KB — un
        // objeto NUEVO creado en este mismo plan no se puede resolver todavía con FindObject (mismo
        // límite documentado en ValidatePartSyntaxTool); ahí corre solo el Paso 1. Nunca persiste
        // nada: validate_part_syntax restaura el Source original en su propio finally.
        private List<string> ValidateAgentProposedCode(AgentDefinition agent, List<ToolCallEntry> actions, string objType, string objName)
        {
            var errors = new List<string>();
            if (actions == null || actions.Count == 0) return errors;

            var createdInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (!string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null)
                    createdInPlan.Add(n.ToString());
            }

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = a.Tool;
                bool isHunks = string.Equals(tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase);
                bool isFullRewrite = AgentFullRewriteTools.Contains(tool ?? string.Empty);
                if (!isHunks && !isFullRewrite) continue; // no es una acción de código, nada que validar aquí

                try
                {
                    string partName, actionObjName, actionObjType, mergedActiveContent;

                    if (isHunks)
                    {
                        actionObjName = GetAgentActionParam(a, "objectName");
                        actionObjType = GetAgentActionParam(a, "objectType") ?? objType;
                        partName = GetAgentActionParam(a, "partName");
                        var hunksJson = GetAgentActionParam(a, "hunks");

                        List<CodeHunk> hunks;
                        try { hunks = ParseHunksForValidation(hunksJson); }
                        catch (Exception ex)
                        {
                            Log.Warn($"[GxBrain] ValidateAgentProposedCode: no se pudo parsear 'hunks' de '{agent.Name}' para {actionObjType}:{actionObjName}: {ex.Message}");
                            continue; // no se puede prevalidar aquí; suggest_code_hunks lo rechazará igual si el hunk es inválido
                        }

                        var isNewHunkObject = actionObjName != null && createdInPlan.Contains(actionObjName);
                        var existingActive = isNewHunkObject ? string.Empty : ReadCurrentAgentPartContent(partName, actionObjName, actionObjType);
                        mergedActiveContent = CodeHunkApplier.BuildActivePreview(existingActive, hunks, out _);
                    }
                    else
                    {
                        ResolveFullRewriteTarget(a, out partName, out var proposedContent);
                        actionObjName = GetAgentActionParam(a, "objectName");
                        actionObjType = GetAgentActionParam(a, "objectType") ?? objType;
                        var isNewObject = actionObjName != null && createdInPlan.Contains(actionObjName);
                        var existingActive = isNewObject ? string.Empty : ReadCurrentAgentPartContent(partName, actionObjName, actionObjType);
                        mergedActiveContent = string.IsNullOrEmpty(existingActive)
                            ? (proposedContent ?? string.Empty)
                            : existingActive.TrimEnd() + "\n" + (proposedContent ?? string.Empty);
                    }

                    if (string.IsNullOrWhiteSpace(mergedActiveContent)) continue;

                    // Paso 1: validación de dominio, texto puro (siempre corre).
                    var domainWarnings = new List<string>();
                    var domainViolations = AgentCodeDomainValidator.Validate(mergedActiveContent, actionObjType, partName, domainWarnings);
                    foreach (var w in domainWarnings)
                        Log.Warn($"[GxBrain] ValidateAgentProposedCode: aviso en {actionObjType}:{actionObjName}/{partName}: {w}");
                    foreach (var v in domainViolations)
                        errors.Add($"{actionObjType}:{actionObjName}/{partName}: {v}");

                    // Paso 2: parser real de GeneXus — solo si el objeto ya existe en la KB.
                    var isNewObjectForParser = actionObjName != null && createdInPlan.Contains(actionObjName);
                    if (!isNewObjectForParser && _toolsWrapper != null && !string.IsNullOrWhiteSpace(actionObjName))
                    {
                        var result = _toolsWrapper.Invoke("validate_part_syntax", new Dictionary<string, object>
                        {
                            { "objectName", actionObjName },
                            { "objectType", actionObjType },
                            { "partName",   partName },
                            { "code",       mergedActiveContent }
                        }, _session);

                        if (result?.Success == true && result.Data != null)
                        {
                            var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result.Data));
                            var hasErrors = jObj.Value<bool?>("hasErrors") ?? false;
                            var isValid = jObj.Value<bool?>("isValid") ?? true;
                            if (hasErrors || !isValid)
                            {
                                var errorTexts = (jObj["errors"] as Newtonsoft.Json.Linq.JArray)?
                                    .Select(e => e.Value<string>("text")).Where(t => !string.IsNullOrWhiteSpace(t)).ToList()
                                    ?? new List<string>();
                                var detail = errorTexts.Count > 0 ? string.Join("; ", errorTexts) : (jObj.Value<string>("errorText") ?? "sintaxis inválida");
                                errors.Add($"{actionObjType}:{actionObjName}/{partName}: {detail}");
                            }
                        }
                        else if (result?.Success == false)
                        {
                            // No es un error de sintaxis del código propuesto — puede ser que el objeto
                            // no se haya podido resolver por otra razón, o la tool no esté disponible.
                            // No bloquear la propuesta por un fallo de infraestructura, solo constancia.
                            Log.Warn($"[GxBrain] ValidateAgentProposedCode: validate_part_syntax no pudo correr para {actionObjType}:{actionObjName}: {result?.Error}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[GxBrain] ValidateAgentProposedCode: excepción validando acción de '{agent.Name}' ({tool}): {ex.Message}");
                }
            }

            return errors;
        }

        // Mismo parseo que SuggestCodeHunksTool.ParseHunks, duplicado a propósito (instancia
        // distinta, sin acceso al privado de esa tool) — solo para construir el preview de
        // validación, nunca para aplicar el hunk de verdad (eso sigue siendo responsabilidad
        // exclusiva de suggest_code_hunks/CodeHunkApplier.Apply).
        private static List<CodeHunk> ParseHunksForValidation(string hunksJson)
        {
            if (string.IsNullOrWhiteSpace(hunksJson)) return new List<CodeHunk>();
            var array = Newtonsoft.Json.Linq.JArray.Parse(hunksJson);
            var result = new List<CodeHunk>();
            foreach (var item in array)
            {
                result.Add(new CodeHunk
                {
                    Op = CodeHunk.ParseOp(item.Value<string>("op")),
                    Anchor = item.Value<string>("anchor"),
                    Content = item.Value<string>("content")
                });
            }
            return result;
        }

        private List<ToolCallEntry> ConvertAgentActionsToCommentedSuggestions(AgentDefinition agent, List<ToolCallEntry> actions,
            out List<string> scopeWarnings)
        {
            var result = new List<ToolCallEntry>();
            scopeWarnings = new List<string>();
            if (actions == null) return result;

            var createdInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (!string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null)
                    createdInPlan.Add(n.ToString());
            }

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = a.Tool;

                // suggest_code_hunks ya es intrínsecamente seguro (CodeHunkApplier nunca toca código
                // activo, cada hunk queda comentado y anclado) — pasa igual que create_object/
                // add_variable, pero forzando el nombre real del agente en vez de confiar en lo que
                // el LLM haya puesto (defensa en profundidad: la atribución del comentario no depende
                // de que el modelo no se equivoque).
                if (string.Equals(tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                {
                    var hunkObjName = GetAgentActionParam(a, "objectName");
                    var hunkObjType = GetAgentActionParam(a, "objectType");
                    var hunkPartName = GetAgentActionParam(a, "partName");
                    var isNewHunkObject = hunkObjName != null && createdInPlan.Contains(hunkObjName);
                    if (!isNewHunkObject)
                    {
                        var existing = ReadCurrentAgentPartContent(hunkPartName, hunkObjName, hunkObjType);
                        if (ContentAlreadyHasAgentSuggestion(existing, agent.Name))
                        {
                            Log.Info($"[GxBrain] Agente '{agent.Name}': ya hay una sugerencia propia sin aplicar en {hunkObjType}:{hunkObjName}/{hunkPartName} — no se repite.");
                            continue;
                        }
                    }

                    if (a.Parameters == null) a.Parameters = new Dictionary<string, object>();
                    a.Parameters["agentName"] = agent.Name;
                    result.Add(a);
                    continue;
                }

                bool isCodeWrite = AgentFullRewriteTools.Contains(tool ?? string.Empty);

                if (!isCodeWrite) { result.Add(a); continue; } // create_object, add_variable, etc. — no es código, pasa igual

                var objName = GetAgentActionParam(a, "objectName");
                var objType = GetAgentActionParam(a, "objectType");
                var isNewObject = objName != null && createdInPlan.Contains(objName);

                ResolveFullRewriteTarget(a, out var partName, out var proposedContent);

                // Objeto nuevo (este mismo plan lo crea): no hay código activo previo — el part
                // entero queda comentado desde el arranque, el objeto se crea "inerte" hasta que
                // alguien decida descomentarlo a mano.
                var existingContent = isNewObject ? string.Empty : ReadCurrentAgentPartContent(partName, objName, objType);

                if (!isNewObject && ContentAlreadyHasAgentSuggestion(existingContent, agent.Name))
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': ya hay una sugerencia propia sin aplicar en {objType}:{objName}/{partName} — no se repite.");
                    continue;
                }

                if (!isNewObject && ChangesExistingLines(existingContent, proposedContent))
                    scopeWarnings.Add($"{partName} de {objType}:{objName}");

                var suggestion = BuildCommentedSuggestionBlock(agent.Name, proposedContent);
                var newContent = string.IsNullOrEmpty(existingContent)
                    ? suggestion
                    : existingContent.TrimEnd() + "\n\n" + suggestion;

                result.Add(new ToolCallEntry
                {
                    Tool = "set_part_content",
                    Parameters = new Dictionary<string, object>
                    {
                        { "objectName", objName },
                        { "objectType", objType },
                        { "partName",   partName },
                        { "content",    newContent }
                    }
                });
            }
            return result;
        }

        private static string GetAgentActionParam(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null) return null;
            return action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }

        // Mapeo tool→(partName, contenido propuesto) para las tools full-rewrite (set_part_content/
        // add_rule/add_event). Factorizado (fix Problema 2, corrida 2026-07-23_222309) para que
        // ConvertAgentActionsToCommentedSuggestions y ValidateAgentProposedCode usen EXACTAMENTE el
        // mismo criterio — antes solo vivía inline en ConvertAgentActionsToCommentedSuggestions.
        private static void ResolveFullRewriteTarget(ToolCallEntry action, out string partName, out string proposedContent)
        {
            var tool = action?.Tool;
            if (string.Equals(tool, "add_rule", StringComparison.OrdinalIgnoreCase))
            {
                partName = "RulesPart";
                proposedContent = GetAgentActionParam(action, "ruleText") ?? GetAgentActionParam(action, "rule") ?? GetAgentActionParam(action, "content");
            }
            else if (string.Equals(tool, "add_event", StringComparison.OrdinalIgnoreCase))
            {
                partName = "EventsPart";
                proposedContent = GetAgentActionParam(action, "eventCode") ?? GetAgentActionParam(action, "code") ?? GetAgentActionParam(action, "content");
            }
            else // set_part_content
            {
                partName = GetAgentActionParam(action, "partName");
                proposedContent = GetAgentActionParam(action, "content");
            }
        }

        private static bool ContentAlreadyHasAgentSuggestion(string content, string agentName)
            => !string.IsNullOrEmpty(content) && content.Contains(AgentSuggestionTag + " " + agentName);

        // Heurística de alcance: ¿el contenido propuesto MODIFICA o BORRA alguna línea del código
        // activo, en vez de solo agregar líneas nuevas? Una línea del original que no aparece igual
        // (ni en contenido ni en posición relativa da igual, solo importa "sigue existiendo tal cual")
        // en lo propuesto significa que se tocó o se eliminó — "preserva todo lo demás" es lo primero
        // que las instrucciones en texto de un agente piden, y lo primero que ni el LLM ni la
        // corrección de Sentinel garantizan. No detecta reordenamientos puros de líneas idénticas
        // (falso negativo aceptable: no rompe nada, solo no lo marca como riesgo).
        private static bool ChangesExistingLines(string existingContent, string proposedContent)
        {
            if (string.IsNullOrWhiteSpace(existingContent)) return false;
            var existingLines = existingContent.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.TrimEnd())
                .Where(l => l.Length > 0);
            var proposedLineSet = new HashSet<string>(
                (proposedContent ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()));
            return existingLines.Any(l => !proposedLineSet.Contains(l));
        }

        // Todo el código propuesto queda como comentario de línea ('//'), nunca '/* */' — el código
        // GeneXus propuesto puede traer sus propios '/* ... */' (obligatorios en parm(), por regla
        // del proyecto) y un '*/' adentro cerraría el bloque comentado antes de tiempo, dejando el
        // resto como código activo sin querer.
        private static string BuildCommentedSuggestionBlock(string agentName, string proposedContent)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// {AgentSuggestionTag} {agentName} — sugerencia automática, revisar y aplicar manualmente si corresponde:");
            foreach (var line in (proposedContent ?? "").Replace("\r\n", "\n").Split('\n'))
                sb.AppendLine("// " + line);
            return sb.ToString();
        }

        // Mismo mapeo tool→resultKey que ExecutionEngine.ReadPartContent — duplicado a propósito
        // (instancia distinta, sin acceso al privado de ExecutionEngine) para leer el código ACTIVO
        // real antes de convertir la propuesta del agente en comentario.
        private string ReadCurrentAgentPartContent(string partName, string objName, string objType)
        {
            string readTool, resultKey;
            switch (partName)
            {
                case "SourcePart":    readTool = "get_source_part"; resultKey = "source"; break;
                case "RulesPart":     readTool = "get_rules_part";  resultKey = "rules";  break;
                case "EventsPart":    readTool = "get_events_part"; resultKey = "events"; break;
                default: return string.Empty;
            }
            if (_toolsWrapper == null) return string.Empty;
            try
            {
                var result = _toolsWrapper.Invoke(readTool, new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }, _session);
                if (!result.Success || result.Data == null) return string.Empty;
                var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result.Data));
                return jObj[resultKey]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] ReadCurrentAgentPartContent('{partName}', '{objType}:{objName}'): {ex.Message}");
                return string.Empty;
            }
        }

    }
}
