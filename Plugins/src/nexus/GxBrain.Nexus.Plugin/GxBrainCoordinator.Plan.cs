using GxBrain.Nexus.Plugin.ReadOnlyGuide;
﻿using System;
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
using GxBrain.Core.Validation;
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
                    var byObject = GroupActionsByPhaseObject(actions);
                    // Un grupo de subtipos comparte fase con la Transaction que lo usa: pueden quedar menos
                    // fases que objetos, y con una sola se valida el plan entero.
                    var autoPhases = byObject.Count >= 2 ? BuildPhasesFromActions(actions, _language) : null;
                    if (autoPhases != null && autoPhases.Count >= 2)
                    {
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
                        return FormatAutoPhasesText(autoPlanId, autoPhases, byObject, InferredForeignKeyNote(actions), callerOrigin, _language);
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
                    {
                        if (IsApplyInProgress) return Msg.ApplyInProgress(_language);
                        var notInPhase = Msg.ActionsNotInCurrentPhase(_language, _phaseOrch?.CurrentPhaseIndex, _phaseOrch?.TotalPhases,
                            string.Join(", ", _phaseOrch?.CurrentPhase?.ObjectNames ?? new System.Collections.Generic.List<string>()));
                        var missingNote = DescribePendingPhaseObjects();
                        return missingNote.Length == 0 ? notInPhase : notInPhase + "\n" + missingNote;
                    }
                }

                var missingTarget = FindMissingMoveTarget(actions);
                if (missingTarget != null) return Msg.PlanRejected(_language, missingTarget);

                // Solo lectura: el DryRun escribe temporales en la KB, así que no se corre. Se revisa leyendo la KB.
                if (!isAgentCall && IsAgentReadOnly())
                {
                    // Un plan nuevo reemplaza al anterior sobre los mismos objetos (igual que la validación normal).
                    InvalidateSupersededPlans(actions);
                    return TakePhaseNoticePrefix() + ValidateReadOnlyPlan(actions, callerOrigin, scopeNote);
                }

                sw.Restart();
                // Corrector interno solo si conduce el chat o un agente; un cliente externo (terminal)
                // recibe los errores del DryRun para corregir él mismo (ver CorrectionPolicy).
                var vc        = ValidateAndCorrect(actions, "",
                    allowInternalCorrection: CorrectionPolicy.AllowsInternalCorrection(callerOrigin, isAgentCall),
                    perfOp: "validate_plan");
                var corrected = vc.Item1;
                var expl      = vc.Item2;
                Log.Info($"[GxBrain/Perf] ValidatePlanForTerminal: ValidateAndCorrect → {sw.ElapsedMilliseconds}ms (acciones corregidas={corrected.Count})");

                if (corrected.Count == 0)
                    return Msg.PlanRejected(_language, expl);

                sw.Restart();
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
                    // El contador se lee ya terminado el DryRun (limpieza incluida):
                    // lo que escribió esta misma validación no la invalida.
                    if (_lastValidateAndCorrectDryRun != null)
                        _planFreshness[planId] = new ValidatedPlanFreshness(_kbWrites.Current, DateTime.UtcNow);
                    _mcpServer?.RegisterValidatedPlan(planId);
                    if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                        _chatPlanIds[planId] = 0;
                }
                LogPerf("validate_plan", "cache", sw);

                if (isAgentCall)
                {
                    var agentActionsJson = JsonConvert.SerializeObject(corrected.Select(a => new
                    {
                        tool       = a.Tool,
                        parameters = (object)a.Parameters
                    }));
                    var agentFkNote = InferredForeignKeyNote(corrected);
                    return (agentFkNote.Length > 0 ? agentFkNote + "\n\n" : "") +
                           "Acciones validadas y corregidas (agente automático).\n" +
                           "planId: " + planId + "\n\n" +
                           "Incluye este JSON EXACTO en tu respuesta final, sin modificarlo:\n" +
                           "{\"actions\":" + agentActionsJson + ",\"explanation\":\"...descripción breve de los cambios...\"}\n\n" +
                           "NO preguntes, NO esperes aprobación — las acciones se aplican directo.";
                }

                sw.Restart();
                bool fromChat = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
                // Formato GxBrain (GxBrainBlocks): lo que hizo GxBrain, el plan y la pregunta, cada uno en su bloque.
                sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Action(Msg.ValidatedAgainstGx(_language),
                    new[] { GxBrain.Core.Formatting.GxBrainBlocks.Done(Msg.PlanValidatedStep(_language, corrected.Count, swTotal.Elapsed.TotalSeconds)) }));
                sb.AppendLine();
                var planBody = new System.Text.StringBuilder();
                if (!string.IsNullOrWhiteSpace(scopeNote)) { planBody.AppendLine(scopeNote.Trim()); planBody.AppendLine(); }
                if (!string.IsNullOrWhiteSpace(expl)) { planBody.AppendLine(expl); planBody.AppendLine(); }
                // Mismo resumen que usa el Chat (BuildCleanPlanExplanation): objeto(s)/tipo + bullets +
                // el código real de set_part_content en bloques ```genexus. Antes Terminal armaba su
                // propio texto sin mostrar el código — el usuario aprobaba a ciegas lo que iba a escribirse.
                planBody.AppendLine(BuildCleanPlanExplanation(corrected, validatedWithDryRun: true, fencedCode: fromChat));
                var fkNote = InferredForeignKeyNote(corrected);
                if (fkNote.Length > 0) { planBody.AppendLine(); planBody.AppendLine(fkNote); }
                // Revisión final de la validación: errores que ya estaban en la KB, o revisión incompleta.
                var reviewNotes = _lastValidateAndCorrectDryRun?.Avisos;
                if (reviewNotes != null && reviewNotes.Count > 0)
                {
                    planBody.AppendLine();
                    planBody.AppendLine(Msg.ReviewNotesTitle(_language));
                    foreach (var note in reviewNotes) planBody.AppendLine("- " + note);
                }
                planBody.AppendLine();
                planBody.Append("planId: " + planId);
                sb.AppendLine(PlanBlock("PLAN", planBody.ToString(), fromChat));
                sb.AppendLine();
                sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Question(Msg.ApprovePlanQuestion(_language)));
                sb.AppendLine();
                sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
                if (fkNote.Length > 0)
                    sb.AppendLine("El plan tiene claves foráneas que quedarán inferidas (ver AVISO). Si alguna debe guardarse, " +
                        "corrige el plan (subtipo o quitar la redundante) y vuelve a validar antes de pedir aprobación.");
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
                    sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO el bloque PLAN completo dentro de su cerca ```, con el ┃ de cada línea (también las de código) — NO lo resumas, NO lo parafrasees; " + Msg.ToneOutsideUserSection + "; " + Msg.UserSectionLanguage + ". Sin JSON. Pregunta si aprueba en texto plano.");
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
            finally
            {
                LogPerf("validate_plan", "total", swTotal);
            }
        }

        // apply_plan: aplica el plan ya aprobado. Revalida (red de seguridad) salvo que la validación previa
        // siga vigente (ver ValidatedPlanFreshness). CREATE ejecuta;
        // MODIFY/DELETE abre el diff en GeneXus y aplica solo si el usuario aprueba el diff.
        private string ApplyPlanForTerminal(string argsJson)
        {
            System.Threading.Interlocked.Increment(ref _applyRunning);
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                EnsureSettings();
                if (_execEngine == null) return Msg.WritePipelineNotInitialized(_language);

                string planId = null;
                try { planId = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["planId"]; }
                catch (Exception ex) { Log.Warn("[GxBrain] Argumentos sin planId legible: " + ex.Message); }
                // confirmed (solo con solo lectura): el usuario confirmó lo que la revisión no pudo comprobar.
                bool confirmed = false;
                try { confirmed = (bool?)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["confirmed"] ?? false; }
                catch (Exception ex) { Log.Warn("[GxBrain] Argumentos sin 'confirmed' legible: " + ex.Message); }

                System.Collections.Generic.List<ToolCallEntry> actions;
                bool fromCache = false;
                if (!string.IsNullOrWhiteSpace(planId) && _validatedPlans.TryGetValue(planId, out var stored))
                {
                    actions = stored;
                    fromCache = true;
                }
                else
                    actions = ExtractActionsFromArgs(argsJson);

                if (actions == null || actions.Count == 0)
                    return Msg.NoPlanToApply(_language);

                // Plan ya aplicado: se responde sin revalidar. Si además toca un objeto inexistente sin
                // crearlo, se sigue el flujo normal para que informe ese problema.
                if (PlanAlreadyApplied(actions, out var appliedBefore) && !FindObjectMissingCreate(actions, out _))
                    return Msg.PlanAlreadyAppliedBefore(_language, appliedBefore);
                LogPerf("apply_plan", "lookup", sw);

                // Solo lectura: se corta antes de revalidar o ejecutar, sin tocar el plan validado. El turno del
                // chat sigue su camino (muestra la tarjeta; el rechazo llega al aprobarla).
                if (IsAgentReadOnly() && !_chatTurnActive)
                {
                    Log.Info("[GxBrain] apply_plan con solo lectura: se guía o se revisa leyendo la KB.");
                    // La guía se copia a mano: cercas sin lenguaje en la terminal.
                    return TakePhaseNoticePrefix() + GxBrain.Core.Formatting.GxBrainBlocks.PlainCodeFences(ReadOnlyApplyText(planId, actions, confirmed));
                }

                // Plan guiado (se entregó la guía con solo lectura) y ahora sin solo lectura: lo que ya está en la KB
                // no se vuelve a crear, y el plan se valida de nuevo aunque tuviera validación previa.
                bool guidedPlan = IsGuidedPlan(planId);
                if (guidedPlan)
                {
                    var guidedOriginal = actions;
                    actions = DropAlreadyInKb(planId, actions, out int alreadyInKb);
                    if (actions.Count == 0)
                        return CompleteGuidedPlanFromKb(planId, guidedOriginal, alreadyInKb);
                    // Lo que ya estaba en la KB cuenta como aplicado para la fase (RecordPhaseApplied es un conjunto:
                    // no duplica); así la fase no se queda esperando objetos que el usuario hizo a mano.
                    if (alreadyInKb > 0 && _phaseOrch != null && _phaseOrch.IsActive)
                        RecordPhaseApplied(guidedOriginal.Where(o => !actions.Any(k => ReferenceEquals(k, o))).ToList());
                }

                sw.Restart();
                string revalidateReason;
                if (guidedPlan)
                    revalidateReason = "el plan se revisó con solo lectura";
                else if (!fromCache || !_planFreshness.TryGetValue(planId, out var freshness))
                    revalidateReason = "no hay una validación previa registrada para este plan";
                else if (!IsSessionAllowed())
                    revalidateReason = "no hay sesión iniciada";
                else
                    revalidateReason = freshness.StaleReason(_kbWrites.Current, DateTime.UtcNow);

                if (revalidateReason == null)
                {
                    Log.Info("[Perf] apply_plan revalidation=skipped");
                }
                else
                {
                    // Red de seguridad: nada llega a la KB sin pasar de nuevo por el DryRun. El corrector interno
                    // (Sentinel) solo se usa si el plan era del chat; un plan de un cliente externo revalida sin
                    // Sentinel (si el DryRun falla, se devuelve el error — el agente externo corrige).
                    Log.Info("[Perf] apply_plan revalidation=required reason=" + revalidateReason);
                    bool isChatPlan = !string.IsNullOrWhiteSpace(planId) && _chatPlanIds.ContainsKey(planId);
                    var vc = ValidateAndCorrect(actions, "",
                        allowInternalCorrection: CorrectionPolicy.AllowsInternalCorrection(
                            isChatPlan ? CorrectionPolicy.ChatOrigin : "terminal", forAgent: false),
                        perfOp: "apply_plan");
                    actions = vc.Item1;
                    if (actions.Count == 0)
                        return Msg.PlanFailedRevalidation(_language, vc.Item2);
                }
                LogPerf("apply_plan", revalidateReason == null ? "skip" : "revalidate", sw);

                // El DryRun de ValidateAndCorrect prueba contra un objeto temporal propio (GxBTemp_) —
                // "ejecutable" no prueba que ESTE plan, tal cual viene, vaya a funcionar contra el objeto
                // real. Si toca un objeto que no existe en la KB y el plan no lo crea, es un plan
                // inválido (bug real reproducido con P_FacturaLinea: terminó mostrando un diff "antes
                // vacío" sobre un objeto inexistente y fallando al aplicar). Cortar aquí, antes de decidir
                // nada más.
                if (FindObjectMissingCreate(actions, out var missingObject))
                    return Msg.PlanMissingCreateForObject(_language, missingObject);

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

                long writesBefore = _kbWrites.Current;
                var result = ApplyPlanCore(actions, isCreate);
                bool applied = WasApplied(result);

                // El plan se descarta solo si se llegó a escribir (ver ValidatedPlanRetention).
                if (!string.IsNullOrWhiteSpace(planId)
                    && ValidatedPlanRetention.ShouldDiscard(writesBefore, _kbWrites.Current, result.Success, applied))
                {
                    _validatedPlans.TryRemove(planId, out _);
                    _planFreshness.TryRemove(planId, out _);
                }

                if (!result.Success) return Msg.NotAppliedError(_language, result.Error ?? Msg.UnknownError(_language));
                var okText = ResultMessage(result) ?? Msg.PlanApplied(_language);
                // Registrarlo como aplicado: sin esto, el chequeo PlanAlreadyApplied de arriba nunca
                // detecta un reenvío posterior de este mismo plan (este camino nunca lo marcaba).
                // Un diff rechazado no cuenta como aplicado.
                if (applied) MarkPlanApplied(actions, okText);
                if (applied) ForgetGuidedPlan(planId);
                var phaseState = DescribePhaseState();
                return string.IsNullOrEmpty(phaseState) ? okText : okText + "\n\n" + phaseState;
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ApplyPlanForTerminal.", ex);
                return Msg.ErrorApplyingPlan(_language, ex.Message);
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref _applyRunning);
                SyncReadOnlyAfterOperation();
                LogPerf("apply_plan", "total", swTotal);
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
            var missingNote = DescribePendingPhaseObjects();
            if (missingNote.Length > 0) sb.AppendLine(missingNote);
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
                if (_phaseOrch != null && _phaseOrch.IsActive && !CanReplacePhasePlan())
                {
                    return Msg.PhasePlanAlreadyRunning(_language, _phaseOrch.Origin ?? "?", _phaseOrch.CurrentPhaseIndex, _phaseOrch.TotalPhases);
                }

                string phasesJson = null;
                try { phasesJson = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["phases"]; }
                catch (Exception ex) { Log.Warn("[GxBrain] Argumentos de fases inválidos: " + ex.Message); }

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

                return FormatProposedPhasesText(planId, phases, auto: false,
                    fromChat: string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase), _language);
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
        private static string FormatProposedPhasesText(string planId, System.Collections.Generic.List<PhaseDefinition> phases, bool auto, bool fromChat, string language = "es")
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
            var body = new System.Text.StringBuilder();
            foreach (var p in phases.OrderBy(p => p.Number))
            {
                body.AppendLine($"{p.Number}. {p.Description}" +
                    (p.ObjectNames != null && p.ObjectNames.Count > 0 ? $" [{string.Join(", ", p.ObjectNames)}]" : ""));
            }
            body.AppendLine();
            body.Append("planId: " + planId);
            sb.AppendLine(PlanBlock(
                auto ? Msg.PhasesAutoDivided(language, CountObjects(phases), phases.Count) : Msg.PhasesPlanOf(language, phases.Count), body.ToString(), fromChat));
            sb.AppendLine();
            sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Question(Msg.ApprovePhasePlanQuestion(language)));
            sb.AppendLine();
            sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
            sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, sin resumir ni parafrasear; " + Msg.ToneOutsideUserSection + (fromChat ? "" : "; " + Msg.UserSectionLanguage) + ". " +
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
            string fkNote, string callerOrigin, string language = "es")
        {
            bool fromChat = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
            var body = new System.Text.StringBuilder();
            foreach (var p in phases.OrderBy(p => p.Number))
            {
                body.AppendLine($"── Fase {p.Number}: {p.Description} ──");
                var group = PhasePlanner.OrderGroupsBeforeUse(byObject
                    .Where(kv => p.ObjectNames.Exists(n => string.Equals(kv.Key.objName, n, StringComparison.OrdinalIgnoreCase)))
                    .SelectMany(kv => kv.Value).ToList());
                if (group.Count > 0)
                    body.AppendLine(BuildCleanPlanExplanation(group, validatedWithDryRun: false, fencedCode: fromChat));
                body.AppendLine();
            }
            if (fkNote.Length > 0) { body.AppendLine(fkNote); body.AppendLine(); }
            body.Append("planId: " + planId);
            sb.AppendLine(PlanBlock(Msg.PhasesAutoDivided(language, CountObjects(phases), phases.Count), body.ToString(), fromChat));
            sb.AppendLine();
            sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Question(Msg.ApprovePhasePlanQuestion(language)));
            sb.AppendLine();
            sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
            sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, " +
                           (fromChat ? "INCLUYENDO todos los bloques ```genexus completos de cada fase tal cual"
                                     : "INCLUYENDO el bloque PLAN completo dentro de su cerca ```, con el ┃ de cada línea (también las de código)") +
                           " — NO los resumas, NO los reemplaces por una tabla ni una descripción corta, " + Msg.ToneOutsideUserSection + (fromChat ? "" : "; " + Msg.UserSectionLanguage) + ". " +
                           "Si el usuario aprueba, llama confirm_phases con planId=\"" + planId + "\". " +
                           "Tras confirmar, trabaja SOLO los objetos de la fase 1 (validate_plan/apply_plan como siempre — " +
                           "si se vuelve a mandar el plan completo, GxBrain filtra solo por los objetos de la fase actual); " +
                           "para avanzar de fase no hace falta nada especial, el sistema avanza solo al aplicar. " +
                           "Si el usuario rechaza, no hagas nada — el plan expira solo.");
            return sb.ToString();
        }

        // El chat interpreta las cercas genexus del cuerpo; la terminal recibe el bloque entero en una sola cerca.
        private static string PlanBlock(string title, string body, bool fromChat)
            => fromChat
                ? GxBrain.Core.Formatting.GxBrainBlocks.Answer(title, body)
                : GxBrain.Core.Formatting.GxBrainBlocks.AnswerForTerminal(title, body);

        // Objetos distintos que abarcan las fases.
        private static int CountObjects(System.Collections.Generic.List<PhaseDefinition> phases)
            => phases.SelectMany(p => p.ObjectNames ?? Enumerable.Empty<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        // Agrupa 'actions' por objeto (mismo criterio que GroupActionsByObject) y arma las PhaseDefinition
        // ordenadas por dependencias (ver PhasePlanner). Equivalente determinístico, sin LLM, del criterio "2+
        // objetos" que PhaseDetector.ShouldUsePhases aplica en el Chat sobre el texto del prompt — aquí se
        // aplica sobre las acciones del plan, porque en Terminal no hay un prompt de texto que interceptar.
        private static System.Collections.Generic.List<PhaseDefinition> BuildPhasesFromActions(
            System.Collections.Generic.List<ToolCallEntry> actions, string language = "es")
        {
            var groups = GroupActionsByPhaseObject(actions)
                .Where(kv => !string.IsNullOrEmpty(kv.Key.objName))
                .Select(kv => (kv.Key.objType, kv.Key.objName, kv.Value)).ToList();
            var phases = new System.Collections.Generic.List<PhaseDefinition>();
            foreach (var unit in PhasePlanner.Build(groups))
            {
                var names = unit.Objects.Select(o => o.Name).ToList();
                var types = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in unit.Objects)
                    if (!string.IsNullOrEmpty(o.Type) && !types.ContainsKey(o.Name)) types[o.Name] = o.Type;
                var joined = string.Join(", ", names);
                phases.Add(new PhaseDefinition
                {
                    Number      = phases.Count + 1,
                    Description = Msg.ApplyChangesOf(language, joined, unit.Objects.Count == 1 ? unit.Objects[0].Type : ""),
                    ObjectNames = names,
                    ObjectTypes = types,
                    Scope       = Msg.OnlyObject(language, joined)
                });
            }
            return phases;
        }

        // Igual que GroupActionsByObject, pero las acciones sobre un atributo que el plan crea (p. ej.
        // Autonumber en la clave de una Transaction nueva) quedan en el grupo de su transacción: no son un
        // objeto aparte ni otra fase. Sin esto, cada transacción con su clave autonumérica se partía en dos.
        private static System.Collections.Generic.Dictionary<(string objType, string objName), System.Collections.Generic.List<ToolCallEntry>> GroupActionsByPhaseObject(
            System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var groups = GroupActionsByObject(actions);
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            foreach (var key in groups.Keys.ToList())
            {
                if (!string.Equals(key.objType, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase)) continue;
                if (!owners.TryGetValue(key.objName ?? "", out var owner) || owner == null) continue;
                var target = groups.Keys.FirstOrDefault(k =>
                    !string.Equals(k.objType, ActionTarget.AttributeType, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(k.objName, owner, StringComparison.OrdinalIgnoreCase));
                if (target.objName == null) continue;
                groups[target].AddRange(groups[key]);
                groups.Remove(key);
            }
            return groups;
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
                catch (Exception ex) { Log.Warn("[GxBrain] Argumentos sin planId legible: " + ex.Message); }

                if (string.IsNullOrWhiteSpace(planId) || !_proposedPhasePlans.TryRemove(planId, out var phases))
                    return Msg.PlanIdNotFound(_language);

                if (_phaseOrch == null) return Msg.PhaseOrchestratorNotInitialized(_language);
                if (_phaseOrch.IsActive)
                {
                    if (!CanReplacePhasePlan())
                        return Msg.PhasePlanAlreadyRunningSimple(_language);
                    // La fase en curso no aplicó nada: se descarta ese plan (lo ya aplicado se conserva).
                    Log.Info("[GxBrain/Phase] Se reemplaza el plan de fases en curso, sin cambios en su fase actual.");
                    var replaced = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                    _phaseOrch.Abort();
                    ReleaseAgentsForAllPhases(replaced);
                }

                // Sin header (config vieja / cliente MCP que no lo manda): "terminal" — mismo
                // comportamiento conservador que había antes de identificar el origen real.
                var origin = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase)
                    ? "chat" : "terminal";
                WireReadOnlyToPhases();
                _phaseOrch.StartPhases(phases, origin: origin);
                ResetRevealTracking();
                // No se vacía _createdInRequest: un mismo pedido puede confirmar varios planes de fases
                // seguidos, y lo creado en uno sigue siendo nuevo para los siguientes (sin diff).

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
                // Con solo lectura, si GxBrain aplicó algo que se pueda deshacer, no se deshace nada: el plan y ese
                // estado se conservan. Si no aplicó nada, el plan se cancela (lo hecho a mano queda en la KB).
                bool readOnly = IsAgentReadOnly();
                if (readOnly && _phaseOrch.UndoableOperations > 0)
                    return Mcp.Execution.ReadOnlyTexts.AbortBlocked(_language, _phaseOrch.AppliedSummaries);
                var allPhasesSnapshot = _phaseOrch.AllPhases;
                var reverted = _phaseOrch.RollbackAllPhases(_session, _toolsWrapper, out var pending);
                _createdInRequest.Clear();
                ReleaseAgentsForAllPhases(allPhasesSnapshot);
                DispatchDeferredAgentsFromCoordinator();
                if (readOnly && pending.Count == 0)
                    return Mcp.Execution.ReadOnlyTexts.PhasesCancelledByHand(_language);
                return pending.Count == 0
                    ? Msg.PhasesReverted(_language, reverted)
                    : Msg.PhasesRevertedPartial(_language, reverted, string.Join("; ", pending));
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
                // Solo lectura: validar escribe temporales en la KB.
                if (IsAgentReadOnly())
                    return Msg.ReadOnlyModeActive(_language) + " El plan no se valida ni se aplica ahora. " +
                           "Incluye sus acciones tal cual en 'actions' de tu respuesta final: quedan como propuesta pendiente.";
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
