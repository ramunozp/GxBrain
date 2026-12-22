using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Localization;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Agents;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Core.Tones;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Firma de 2 parámetros (compatible con el delegado Func<string,string,string> del servidor MCP compartido: chat/terminal).
        private string ValidatePlanForTerminal(string argsJson, string callerOrigin = null)
            => ValidatePlanCore(argsJson, callerOrigin, forAgent: false);

        private string ValidatePlanCore(string argsJson, string callerOrigin, bool forAgent)
        {
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                EnsureSettings();
                var actions = ExtractActionsFromArgs(argsJson);
                Log.Info($"[GxBrain/Perf] ValidatePlanForTerminal: ExtractActionsFromArgs → {sw.ElapsedMilliseconds}ms ({actions.Count} acciones)");
                if (actions.Count == 0)
                    return Msg.NoActionsToValidate(_language);

                // Quién llamó validate_plan lo decide el servidor MCP que recibió la llamada: el servidor DEDICADO de una
                // corrida de agente (ValidatePlanForAgent) pasa forAgent=true; el compartido (chat/terminal) nunca.
                // Antes se inferia por _chatTurnActive + _activeBackgroundAgentByObject.Count, y un agente que llamaba
                // mientras el usuario chateaba se trataba como chat (issue #5).
                bool isAgentCall = forAgent;

                // Auto-detección de fases (Terminal): mismo criterio que el Chat (2+ objetos → fases),
                // pero SIN depender de que el modelo llame propose_phases por su cuenta. Solo aplica si no
                // hay ya una fase en curso — con una activa, el plan que llega ya debería venir escopeado
                // (y si no, el filtro de más abajo lo recorta). No aplica para agentes: el agente aplica
                // directo, sin fases.
                if (!isAgentCall && (_phaseOrch == null || !_phaseOrch.IsActive))
                {
                    var byObject = GroupActionsByObject(actions);
                    if (byObject.Count >= 2)
                    {
                        var autoPhases = BuildPhasesFromActions(actions, _language);
                        var autoPlanId = Guid.NewGuid().ToString("N");
                        // Mismo mecanismo que ProposePhasesForTerminal: si el modelo llamó validate_plan
                        // (en vez de propose_phases) desde el Chat, igual guardamos aquí el plan real para
                        // que ProcessPrompt arme la tarjeta con botones sin depender de que la respuesta
                        // final del modelo lo relaye bien — bug real, verificado en log: el modelo agregó
                        // una acción inventada ("question") en su respuesta y el plan validado se perdió
                        // porque este camino (a diferencia de propose_phases) no llenaba _pendingChatPhasePlan.
                        if (_chatTurnActive && string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                            _pendingChatPhasePlan = autoPhases;
                        _proposedPhasePlans[autoPlanId] = autoPhases;
                        Log.Info($"[GxBrain/Phase] Terminal: auto-detectadas {autoPhases.Count} fase(s) ({byObject.Count} objetos) en validate_plan. planId={autoPlanId}.");
                        // Aquí GxBrain ya tiene las acciones reales de cada fase (las derivó de ellas), así
                        // que se puede mostrar el código formateado de cada una en el mismo momento en que
                        // se propone el plan — no hace falta esperar a que se confirme cada fase por separado.
                        return FormatAutoPhasesText(autoPlanId, autoPhases, byObject, _language);
                    }
                }

                // Con una fase activa (iniciada desde Chat o desde Terminal), solo se valida lo que
                // corresponde a la fase actual — mismo criterio que usa ProcessPrompt en Chat.
                // Para agentes, el plan completo se valida sin filtrar: el agente no participa en fases.
                string scopeNote = "";
                if (!isAgentCall)
                {
                    actions = FilterActionsToCurrentPhase(actions, ref scopeNote);
                    if (actions.Count == 0)
                        return Msg.ActionsNotInCurrentPhase(_language, _phaseOrch?.CurrentPhaseIndex, _phaseOrch?.TotalPhases,
                            string.Join(", ", _phaseOrch?.CurrentPhase?.ObjectNames ?? new System.Collections.Generic.List<string>()));
                }

                sw.Restart();
                var vc        = ValidateAndCorrect(actions, "");
                var corrected = vc.Item1;
                var expl      = vc.Item2;
                Log.Info($"[GxBrain/Perf] ValidatePlanForTerminal: ValidateAndCorrect → {sw.ElapsedMilliseconds}ms (acciones corregidas={corrected.Count})");

                if (corrected.Count == 0)
                    return Msg.PlanRejected(_language, expl);

                // Dependencias reales (ver DryRunEngine) que ESTA validación comprometió contra la KB real
                // antes de mostrar el plan por Terminal — guardadas para poder revertirlas si el plan
                // nunca se aprueba (ver RollbackPendingRealDependencyCommits).
                _pendingRealDependencyCommits = _lastValidateAndCorrectDryRun?.RealDependencyCommits;

                // Descartar cualquier plan pendiente de un intento anterior de ESTA MISMA edición — el
                // modelo suele iterar varias veces (validate_plan repetido) hasta llegar a la versión que
                // realmente quiere dar. Bug real, reproducido: el modelo iteró 9 veces la modificación de
                // P_Impuesto, cada vez mejor; el usuario terminó aprobando el planId del PRIMER intento
                // (peor, sin comentarios, con el % hardcodeado) porque seguía siendo una tarjeta válida,
                // y set_part_content pisó por completo el código bueno que ya existía.
                InvalidateSupersededPlans(corrected);

                var planId = Guid.NewGuid().ToString("N");
                if (!isAgentCall)
                {
                    _validatedPlans[planId] = corrected;
                    if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                        _chatPlanIds[planId] = 0;
                }

                if (isAgentCall)
                {
                    var agentActionsJson = JsonConvert.SerializeObject(corrected.Select(a => new
                    {
                        tool       = a.Tool,
                        parameters = (object)a.Parameters
                    }));
                    return "Acciones validadas y corregidas (agente automático).\n" +
                           "planId: " + planId + "\n\n" +
                           "Incluye este JSON EXACTO en tu respuesta final, sin modificarlo:\n" +
                           "{\"actions\":" + agentActionsJson + ",\"explanation\":\"...descripción breve de los cambios...\"}\n\n" +
                           "NO preguntes, NO esperes aprobación — las acciones se aplican directo.";
                }

                sw.Restart();
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
                sb.AppendLine("planId: " + planId);
                if (!string.IsNullOrWhiteSpace(scopeNote)) { sb.AppendLine(); sb.AppendLine(scopeNote.Trim()); }
                if (!string.IsNullOrWhiteSpace(expl)) { sb.AppendLine(); sb.AppendLine(expl); }
                sb.AppendLine();
                // Mismo resumen que usa el Chat (BuildCleanPlanExplanation): objeto(s)/tipo + bullets +
                // el código real de set_part_content en bloques ```genexus. Antes Terminal armaba su
                // propio texto sin mostrar el código — el usuario aprobaba a ciegas lo que iba a escribirse.
                sb.AppendLine(BuildCleanPlanExplanation(corrected));
                sb.AppendLine();
                sb.AppendLine(Msg.ApprovePlanQuestion(_language));
                sb.AppendLine();
                sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
                var actionsJson = JsonConvert.SerializeObject(corrected.Select(a => new
                {
                    tool       = a.Tool,
                    parameters = (object)a.Parameters
                }));
                // Antes se mandaban SIEMPRE las dos instrucciones juntas (CHAT y TERMINAL) y se dejaba
                // que el modelo adivinara cuál le tocaba — bug real, reproducido en casi TODAS las
                // llamadas: el modelo respondía en texto plano (rama TERMINAL) aunque el origen fuera
                // chat, y GxBrain tenía que recuperar el plan del caché (_validatedPlans) en vez de
                // recibirlo en la respuesta. callerOrigin YA distingue el origen real (header
                // X-GxBrain-Origin) — usarlo aquí para mandar SOLO la instrucción que corresponde.
                if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                {
                    // Bug real, reproducido: el modelo entendía que debía "esperar la aprobación" del
                    // usuario en un turno futuro antes de mandar las acciones, y mandaba "actions":[]
                    // (vacío) a propósito — pese a que la instrucción ya le daba el JSON armado con las
                    // acciones adentro. Estas 'actions' SON la propuesta con botones (no hay un paso
                    // separado después) — GxBrain arma la tarjeta Aprobar/Rechazar a partir de ESTE
                    // array. Explicitarlo para que no lo confunda con el flujo de Terminal (donde sí
                    // espera un "sí" en texto y recién ahí llama apply_plan).
                    sb.AppendLine("Responde con este JSON EXACTO — copia el array 'actions' TAL CUAL, no lo dejes vacío. " +
                        "Estas acciones SON la propuesta: el chat las muestra al usuario con botones Aprobar/Rechazar automáticamente. " +
                        "No hay un paso separado donde se espera un 'sí' en texto y solo entonces se mandan — mándalas YA, en esta misma respuesta. " +
                        "El JSON no se ve en pantalla, solo 'explanation':");
                    sb.AppendLine("{\"actions\":" + actionsJson + ",\"explanation\":\"...explicación del plan...\"}");
                }
                else
                {
                    sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO los bloques ```genexus completos tal cual — NO los resumas, NO los parafrasees, NO apliques tono/personaje dentro de esa sección (el tono va solo en tu saludo o pregunta final, fuera del plan). Sin JSON. Pregunta si aprueba en texto plano.");
                }
                sb.AppendLine();
                sb.AppendLine("Si el usuario aprueba, action: aplicar el plan con planId=\"" + planId + "\". Si rechaza, no hagas nada.");

                Log.Info($"[GxBrain/Perf] ValidatePlanForTerminal: BuildResponse → {sw.ElapsedMilliseconds}ms | TOTAL={swTotal.ElapsedMilliseconds}ms");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ValidatePlanForTerminal.", ex);
                return Msg.ErrorValidatingPlan(_language, ex.Message);
            }
        }

        // apply_plan: aplica el plan ya aprobado. Revalida SIEMPRE (red de seguridad). CREATE ejecuta;
        // MODIFY/DELETE abre el diff en GeneXus y aplica solo si el usuario aprueba el diff.
        private string ApplyPlanForTerminal(string argsJson)
        {
            try
            {
                EnsureSettings();
                if (_execEngine == null) return Msg.WritePipelineNotInitialized(_language);

                string planId = null;
                try { planId = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["planId"]; }
                catch { /* sin planId */ }

                System.Collections.Generic.List<ToolCallEntry> actions;
                if (!string.IsNullOrWhiteSpace(planId) && _validatedPlans.TryGetValue(planId, out var stored))
                    actions = stored;
                else
                    actions = ExtractActionsFromArgs(argsJson);

                if (actions == null || actions.Count == 0)
                    return Msg.NoPlanToApply(_language);

                // Red de seguridad: nada llega a la KB sin pasar de nuevo por DryRun + Sentinel.
                var vc = ValidateAndCorrect(actions, "");
                actions = vc.Item1;
                if (actions.Count == 0)
                    return Msg.PlanFailedRevalidation(_language, vc.Item2);

                // El DryRun de ValidateAndCorrect prueba contra un objeto temporal propio (GxBTemp_) —
                // "ejecutable" no prueba que ESTE plan, tal cual viene, vaya a funcionar contra el objeto
                // real. Si toca un objeto que no existe en la KB y el plan no lo crea, es un plan
                // inválido (bug real reproducido con P_FacturaLinea: terminó mostrando un diff "antes
                // vacío" sobre un objeto inexistente y fallando al aplicar). Cortar aquí, antes de decidir
                // nada más.
                if (PhaseActionsMissingCreate(actions))
                    return Msg.PlanMissingCreateForObject(_language);

                // Bug real, reproducido (P_FacturaLinea, P_CotizacionCompleta): este camino (apply_plan
                // llamado directo por el modelo vía MCP) nunca chequeaba "plan ya aplicado" — a
                // diferencia de HandleApprove (botón del chat), que sí lo hace. El modelo reenviaba el
                // MISMO plan de creación una segunda vez creyendo que no se había aplicado (por la misma
                // confusión de "actions vacío"/confirmación de otros bugs de hoy); GeneXus rechazaba el
                // add_variable duplicado, se disparaba un rollback parcial, y el sistema terminaba
                // mostrando un diff de "modificación" sobre un objeto recién creado — muy confuso.
                if (PlanAlreadyApplied(actions, out var prevApplied))
                    return Msg.PlanAlreadyAppliedBefore(_language, prevApplied);

                bool isCreate = actions.Exists(a => string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase));

                // Se bloquea SIEMPRE (CREATE y MODIFY/DELETE por igual) si esta llamada la disparó el
                // motor embebido de Chat en medio de su propio turno (_chatTurnActive) — ahí ningún humano
                // vio ni aprobó nada todavía. Antes esto solo corría para isCreate: un MODIFY/DELETE
                // llamado por el modelo mid-turno se colaba directo a ApplyPlanCore, que para no-CREATE
                // abre el diff (ShowDiffBlocking) sin que existiera una tarjeta previa de "aprobar plan"
                // en el chat — bug real reportado por el usuario ("aparece el diff junto al aprobar en el
                // chat, no tiene sentido"), y encima dejaba el botón "Rechazar" del plan desconectado de un
                // diff que ya se había aplicado de verdad. El conducto regular es siempre: aprobar plan
                // (tarjeta del chat) → aprobar diff (ventana), nunca al revés ni salteado.
                // Si viene de Terminal (_chatTurnActive=false), el intercambio de texto de validate_plan
                // ("¿Aprueba?" → el humano responde en la terminal → recién ahí el modelo llama apply_plan)
                // ES la aprobación explícita — no hace falta pedir una segunda confirmación, igual que en
                // Chat una vez aprobado no se vuelve a preguntar. Dejamos el plan en _validatedPlans (sin
                // tocar) para que, si el modelo de Chat no la relaya en su propia respuesta, la red de
                // seguridad de ProcessPrompt la recupere.
                if (_chatTurnActive)
                {
                    var accion = isCreate ? Msg.CreateObjectAction(_language) : Msg.ModifyDeleteObjectAction(_language);
                    return Msg.NotAppliedYetShowPlan(_language, accion, planId);
                }

                var result = ApplyPlanCore(actions, isCreate);

                if (!string.IsNullOrWhiteSpace(planId)) _validatedPlans.TryRemove(planId, out _);

                if (!result.Success) return Msg.NotAppliedError(_language, result.Error ?? Msg.UnknownError(_language));
                var okText = ResultMessage(result) ?? Msg.PlanApplied(_language);
                // Registrarlo como aplicado: sin esto, el chequeo PlanAlreadyApplied de arriba nunca
                // detecta un reenvío posterior de este mismo plan (este camino nunca lo marcaba).
                MarkPlanApplied(actions, okText);
                var phaseState = DescribePhaseState();
                return string.IsNullOrEmpty(phaseState) ? okText : okText + "\n\n" + phaseState;
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ApplyPlanForTerminal.", ex);
                return Msg.ErrorApplyingPlan(_language, ex.Message);
            }
        }

        // Texto de estado del plan de fases en curso, compartido por ApplyPlanForTerminal (tras aplicar)
        // y get_phase_status (consulta explícita). Vacío si no hay fases activas.
        private string DescribePhaseState()
        {
            if (_phaseOrch == null || !_phaseOrch.IsActive) return "";
            var phase = _phaseOrch.CurrentPhase;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Msg.PhaseStateHeader(_language, _phaseOrch.Origin));
            sb.AppendLine(Msg.PhaseStateLine(_language, _phaseOrch.CurrentPhaseIndex, _phaseOrch.TotalPhases, phase?.Description));
            if (phase?.ObjectNames != null && phase.ObjectNames.Count > 0)
                sb.AppendLine(Msg.PhaseObjectsLabel(_language) + string.Join(", ", phase.ObjectNames));
            if (!string.IsNullOrWhiteSpace(phase?.Scope))
                sb.AppendLine(Msg.PhaseScopeLabel(_language) + phase.Scope);
            var prevCtx = _phaseOrch.GetPreviousPhasesContext();
            if (!string.IsNullOrEmpty(prevCtx)) sb.Append(prevCtx);
            return sb.ToString().TrimEnd();
        }

        // ── Flujo de fases desde el Terminal: propose_phases → confirm_phases, más get/abort ────────

        // propose_phases: el LLM externo (opencode) ya decidió cómo trocear su propio pedido. Aquí solo
        // se valida forma y se gatea contra el orquestador compartido con el Chat — nunca se dispara el
        // motor LLM embebido (_llmClient) desde este camino (ver comentario en el campo, "solo Chat").
        private string ProposePhasesForTerminal(string argsJson, string callerOrigin)
        {
            try
            {
                if (_phaseOrch != null && _phaseOrch.IsActive)
                {
                    return Msg.PhasePlanAlreadyRunning(_language, _phaseOrch.Origin ?? "?", _phaseOrch.CurrentPhaseIndex, _phaseOrch.TotalPhases);
                }

                string phasesJson = null;
                try { phasesJson = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["phases"]; }
                catch { /* formato inválido, se maneja abajo */ }

                if (string.IsNullOrWhiteSpace(phasesJson))
                    return Msg.NoPhasesReceived(_language);

                System.Collections.Generic.List<PhaseDefinition> phases;
                try { phases = JsonConvert.DeserializeObject<System.Collections.Generic.List<PhaseDefinition>>(phasesJson); }
                catch (Exception ex)
                {
                    return Msg.PhasesParseFailed(_language, ex.Message);
                }

                if (phases == null || phases.Count < 2)
                    return Msg.PhasesNeedAtLeastTwo(_language);
                if (phases.Any(p => string.IsNullOrWhiteSpace(p?.Description)))
                    return Msg.PhasesNeedDescription(_language);

                var planId = Guid.NewGuid().ToString("N");
                _proposedPhasePlans[planId] = phases;

                // origin=chat: guardamos el plan de ESTE turno para que ProcessPrompt lo adjunte
                // como tarjeta real (botones) en su respuesta final, en vez de depender de que el
                // modelo relaye el texto y después llame confirm_phases por su cuenta al "sí".
                if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                    _pendingChatPhasePlan = phases;

                return FormatProposedPhasesText(planId, phases, auto: false, _language);
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ProposePhasesForTerminal.", ex);
                return Msg.ErrorProposingPhasePlan(_language, ex.Message);
            }
        }

        // Texto de "PARA EL USUARIO / INSTRUCCIÓN INTERNA" para un plan de fases recién propuesto —
        // compartido entre propose_phases (fases que el modelo arma él mismo) y la auto-detección de
        // validate_plan (fases que GxBrain arma solo, agrupando por objeto, sin LLM de por medio).
        private static string FormatProposedPhasesText(string planId, System.Collections.Generic.List<PhaseDefinition> phases, bool auto, string language = "es")
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
            if (auto)
                sb.AppendLine(Msg.PhasesAutoDivided(language, phases.Count));
            else
                sb.AppendLine(Msg.PhasesPlanOf(language, phases.Count));
            foreach (var p in phases.OrderBy(p => p.Number))
            {
                sb.AppendLine($"{p.Number}. {p.Description}" +
                    (p.ObjectNames != null && p.ObjectNames.Count > 0 ? $" [{string.Join(", ", p.ObjectNames)}]" : ""));
            }
            sb.AppendLine();
            sb.AppendLine("planId: " + planId);
            sb.AppendLine();
            sb.AppendLine(Msg.ApprovePhasePlanQuestion(language));
            sb.AppendLine();
            sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
            sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, sin resumir ni parafrasear, sin aplicar tono/personaje dentro de ella. " +
                           "Si el usuario aprueba, llama confirm_phases con planId=\"" + planId + "\". " +
                           "Tras confirmar, trabaja SOLO los objetos de la fase 1 (validate_plan/apply_plan como siempre — " +
                           "si se vuelve a mandar el plan completo, GxBrain filtra solo por los objetos de la fase actual); " +
                           "para avanzar de fase no hace falta nada especial, el sistema avanza solo al aplicar. " +
                           "Si el usuario rechaza, no hagas nada — el plan expira solo.");
            return sb.ToString();
        }

        // Igual que FormatProposedPhasesText(auto:true), pero con el código real de cada fase debajo de su
        // descripción — aquí, a diferencia de propose_phases (donde el modelo describe fases que todavía no
        // tienen acciones concretas), GxBrain YA tiene las acciones completas de cada fase (las derivó de
        // ellas en BuildPhasesFromActions), así que no hace falta esperar a confirmar cada fase para
        // mostrar qué código se va a escribir.
        private string FormatAutoPhasesText(string planId, System.Collections.Generic.List<PhaseDefinition> phases,
            System.Collections.Generic.Dictionary<(string objType, string objName), System.Collections.Generic.List<ToolCallEntry>> byObject,
            string language = "es")
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
            sb.AppendLine(Msg.PhasesAutoDivided(language, phases.Count));
            sb.AppendLine();
            foreach (var p in phases.OrderBy(p => p.Number))
            {
                sb.AppendLine($"── Fase {p.Number}: {p.Description} ──");
                var objName = p.ObjectNames != null && p.ObjectNames.Count > 0 ? p.ObjectNames[0] : null;
                var group = byObject.FirstOrDefault(kv => string.Equals(kv.Key.objName, objName, StringComparison.OrdinalIgnoreCase)).Value;
                if (group != null && group.Count > 0)
                    sb.AppendLine(BuildCleanPlanExplanation(group));
                sb.AppendLine();
            }
            sb.AppendLine("planId: " + planId);
            sb.AppendLine();
            sb.AppendLine(Msg.ApprovePhasePlanQuestion(language));
            sb.AppendLine();
            sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
            sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO todos los bloques ```genexus completos de cada fase tal cual — NO los resumas, NO los reemplaces por una tabla ni una descripción corta, NO apliques tono/personaje dentro de esa sección (el tono va solo en tu saludo o pregunta final, fuera del plan y del código). " +
                           "Si el usuario aprueba, llama confirm_phases con planId=\"" + planId + "\". " +
                           "Tras confirmar, trabaja SOLO los objetos de la fase 1 (validate_plan/apply_plan como siempre — " +
                           "si se vuelve a mandar el plan completo, GxBrain filtra solo por los objetos de la fase actual); " +
                           "para avanzar de fase no hace falta nada especial, el sistema avanza solo al aplicar. " +
                           "Si el usuario rechaza, no hagas nada — el plan expira solo.");
            return sb.ToString();
        }

        // Agrupa 'actions' por objeto (mismo criterio que GroupActionsByObject) y arma una PhaseDefinition
        // por objeto, en el orden en que aparecen. Equivalente determinístico, sin LLM, del criterio "2+
        // objetos" que PhaseDetector.ShouldUsePhases aplica en el Chat sobre el texto del prompt — aquí se
        // aplica sobre las acciones del plan, porque en Terminal no hay un prompt de texto que interceptar.
        private static System.Collections.Generic.List<PhaseDefinition> BuildPhasesFromActions(
            System.Collections.Generic.List<ToolCallEntry> actions, string language = "es")
        {
            var groups = GroupActionsByObject(actions);
            var phases = new System.Collections.Generic.List<PhaseDefinition>();
            int n = 1;
            foreach (var kv in groups)
            {
                var objName = kv.Key.objName;
                var objType = kv.Key.objType;
                if (string.IsNullOrEmpty(objName)) continue;
                phases.Add(new PhaseDefinition
                {
                    Number      = n++,
                    Description = Msg.ApplyChangesOf(language, objName, objType),
                    ObjectNames = new System.Collections.Generic.List<string> { objName },
                    Scope       = Msg.OnlyObject(language, objName)
                });
            }
            return phases;
        }

        // Backstop determinístico para DecomposeIntoPhases: el modelo recibe la instrucción "máximo
        // N objeto(s) por fase" pero puede ignorarla (sobre todo modelos free) — aquí se garantiza en
        // código, sin otra llamada al LLM. Cualquier fase con más de maxObjPerPhase objetos se reemplaza
        // por N fases de a maxObjPerPhase, conservando descripción/scope originales y renumerando todo.
        private static System.Collections.Generic.List<PhaseDefinition> SplitOversizedPhases(
            System.Collections.Generic.List<PhaseDefinition> phases, int maxObjPerPhase)
        {
            if (phases == null || maxObjPerPhase <= 0) return phases;
            var result = new System.Collections.Generic.List<PhaseDefinition>();
            foreach (var p in phases)
            {
                var names = p?.ObjectNames;
                if (names == null || names.Count <= maxObjPerPhase)
                {
                    if (p != null) result.Add(p);
                    continue;
                }
                for (int i = 0; i < names.Count; i += maxObjPerPhase)
                {
                    var chunk = names.GetRange(i, Math.Min(maxObjPerPhase, names.Count - i));
                    // Bug real: aquí no se copiaba ObjectTypes, así que una fase con objetos NUEVOS que
                    // excedía el límite del tier perdía el tipo GeneXus declarado para cada uno al
                    // partirse — ContextService no podía cargar el RAG del tipo correcto antes de crearlo.
                    var chunkTypes = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (p.ObjectTypes != null)
                        foreach (var name in chunk)
                            if (p.ObjectTypes.TryGetValue(name, out var t))
                                chunkTypes[name] = t;
                    result.Add(new PhaseDefinition
                    {
                        Description = p.Description + " (" + string.Join(", ", chunk) + ")",
                        ObjectNames = chunk,
                        ObjectTypes = chunkTypes,
                        Scope       = p.Scope,
                        // Mismo detalle verbatim para todos los sub-chunks: partir una fase por límite de
                        // objetos-por-fase no debe perder el fragmento del pedido original (ver comentario
                        // en PhaseDefinition.RequestedDetails).
                        RequestedDetails = p.RequestedDetails
                    });
                }
            }
            for (int i = 0; i < result.Count; i++) result[i].Number = i + 1;
            return result;
        }

        // confirm_phases: arranca el PhaseOrchestrator compartido con el Chat (equivalente Terminal de
        // HandleConfirmPhasePlan). callerOrigin viene del header X-GxBrain-Origin de la conexión MCP
        // que hizo la llamada ("chat" o "terminal", según qué opencode.json la originó) — antes se
        // asumía "terminal" siempre que se llegaba por este tool, lo cual era falso cuando el propio
        // Chat confirmaba llamando al tool en vez de por el botón del panel: el plan quedaba marcado
        // como ajeno a GxBrain y el Coordinator nunca auto-avanzaba a la fase siguiente.
        private string ConfirmPhasesForTerminal(string argsJson, string callerOrigin)
        {
            try
            {
                string planId = null;
                try { planId = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["planId"]; }
                catch { /* sin planId */ }

                if (string.IsNullOrWhiteSpace(planId) || !_proposedPhasePlans.TryRemove(planId, out var phases))
                    return Msg.PlanIdNotFound(_language);

                if (_phaseOrch == null) return Msg.PhaseOrchestratorNotInitialized(_language);
                if (_phaseOrch.IsActive)
                    return Msg.PhasePlanAlreadyRunningSimple(_language);

                // Sin header (config vieja / cliente MCP que no lo manda): "terminal" — mismo
                // comportamiento conservador que había antes de identificar el origen real.
                var origin = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase)
                    ? "chat" : "terminal";
                _phaseOrch.StartPhases(phases, origin: origin);

                var planObjKeys = phases
                    .Where(p => p?.ObjectNames != null)
                    .SelectMany(p => p.ObjectNames.Select(n => AgentKeyOf(
                        p.ObjectTypes != null && p.ObjectTypes.TryGetValue(n, out var t) ? t : null, n)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var toCancel = _coord.OnPlanStarted(planObjKeys);
                CancelRunningAgentsForPlan(toCancel);

                Log.Info($"[GxBrain/Phase] {phases.Count} fase(s) iniciadas vía confirm_phases (origin={origin}).");

                if (origin == "chat")
                    System.Threading.Tasks.Task.Run(() => ExecuteNextPhase());

                var phase = _phaseOrch.CurrentPhase;
                return Msg.PhaseStarted(_language, _phaseOrch.CurrentPhaseIndex, _phaseOrch.TotalPhases, phase?.Description,
                    phase?.ObjectNames != null && phase.ObjectNames.Count > 0 ? string.Join(", ", phase.ObjectNames) : null,
                    !string.IsNullOrWhiteSpace(phase?.Scope) ? phase.Scope : null,
                    origin == "chat");
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ConfirmPhasesForTerminal.", ex);
                return Msg.ErrorConfirmingPhasePlan(_language, ex.Message);
            }
        }

        // get_phase_status: consulta de solo lectura del estado del orquestador compartido.
        private string GetPhaseStatusForTerminal(string argsJson)
        {
            try
            {
                var state = DescribePhaseState();
                return string.IsNullOrEmpty(state) ? Msg.NoPhasePlanRunning(_language) : state;
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] GetPhaseStatusForTerminal.", ex);
                return Msg.ErrorQueryingPhaseStatus(_language, ex.Message);
            }
        }

        // abort_phases: cancela el plan en curso y revierte (rollback) lo ya aplicado en esta corrida.
        // Contraparte Terminal del botón "Rechazar" que ya existe en la tarjeta de fases del Chat.
        private string AbortPhasesForTerminal(string argsJson)
        {
            try
            {
                if (_chatTurnActive)
                    return "abort_phases solo puede ejecutarse desde el panel (el LLM no debe llamarla).";
                if (_phaseOrch == null || !_phaseOrch.IsActive) return Msg.NoPhasePlanToCancel(_language);
                // Capturar ANTES de RollbackAllPhases (que vacía el estado interno): fix 2026-07-24, este
                // punto no liberaba NINGÚN agente pospuesto — quedaban encolados para siempre tras
                // cancelar el plan desde Terminal.
                var allPhasesSnapshot = _phaseOrch.AllPhases;
                var reverted = _phaseOrch.RollbackAllPhases(_session, _toolsWrapper);
                ReleaseAgentsForAllPhases(allPhasesSnapshot);
                DispatchDeferredAgentsFromCoordinator();
                return Msg.PhasesReverted(_language, reverted);
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] AbortPhasesForTerminal.", ex);
                return Msg.ErrorCancellingPhasePlan(_language, ex.Message);
            }
        }

        // ── Flujo de plan desde el CHAT (no bloquea el panel) ────────────────────
        // Nota: la resolución/aplicación real del plan (ResolvePlanActionsForChat, ApplyPlanCore,
        // ShowDiffBlocking, ExecuteReadsKeepWrites) vive en GxBrainCoordinator.Plan.Apply.cs.

        // Agrupa los diffs por OBJETO (una pestaña por objeto). Si un objeto cambia varias parts,
        // se apilan en la misma pestaña con un encabezado por part.
        // validate_plan del servidor DEDICADO de un agente: antes de validar, cada acción del plan pasa por
        // AgentWritePolicy (tool permitida + objeto disparador). Si alguna no pasa se rechaza el plan completo,
        // con el motivo, para que el agente lo corrija; no se valida ni se ejecuta nada fuera de política.
        private string ValidatePlanForAgent(AgentWriteContext ctx, string argsJson, string callerOrigin)
        {
            try
            {
                var actions = ExtractActionsFromArgs(argsJson);
                var verdicts = AgentWritePolicy.EvaluateActions(actions, ctx,
                    name => AgentWritePolicy.Classify(_toolsWrapper, name));
                var denied = verdicts.Where(v => !v.decision.Allowed).ToList();
                if (denied.Count > 0)
                {
                    Log.Warn($"[GxBrain] validate_plan de agente '{ctx}' rechazado por política: {denied.Count} acción(es) fuera de política.");
                    return "Plan RECHAZADO por la política de agentes. Acciones no permitidas:\n" +
                           string.Join("\n", denied.Select(v => "- " + (v.action?.Tool ?? "(sin tool)") + ": " + v.decision.Reason)) +
                           "\nCorrige el plan: solo tools de la lista permitida y solo sobre el objeto " + ctx.ObjectType + ":" + ctx.ObjectName + ".";
                }
                return ValidatePlanCore(argsJson, callerOrigin, forAgent: true);
            }
            catch (Exception ex)
            {
                Log.Error($"[GxBrain] ValidatePlanForAgent('{ctx}').", ex);
                return "Error de validación: " + ex.Message;
            }
        }

        private static System.Collections.Generic.List<ToolCallEntry> ExtractActionsFromArgs(string argsJson)
        {
            try
            {
                var j = JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
                var tok = j["actions"];
                if (tok == null) return new System.Collections.Generic.List<ToolCallEntry>();
                if (tok.Type == JTokenType.String)
                    return ParseActions((string)tok);
                if (tok.Type == JTokenType.Array)
                    return tok.ToObject<System.Collections.Generic.List<ToolCallEntry>>() ?? new System.Collections.Generic.List<ToolCallEntry>();
                return new System.Collections.Generic.List<ToolCallEntry>();
            }
            catch { return new System.Collections.Generic.List<ToolCallEntry>(); }
        }


        // Texto del último pedido de usuario persistido (turno inmediatamente anterior). Se usa para que
        // un follow-up corto ("procesalo", "dale", "hazlo") herede el contexto al detectar fases —
        // sin esto, PhaseDetector solo ve el texto literal del follow-up y nunca dispara.
    }
}
