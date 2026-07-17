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
        private string ValidatePlanForTerminal(string argsJson, string callerOrigin = null)
        {
            try
            {
                EnsureSettings();
                var actions = ExtractActionsFromArgs(argsJson);
                if (actions.Count == 0)
                    return Msg.NoActionsToValidate(_language);

                // Auto-detección de fases (Terminal): mismo criterio que el Chat (2+ objetos → fases),
                // pero SIN depender de que el modelo llame propose_phases por su cuenta. Solo aplica si no
                // hay ya una fase en curso — con una activa, el plan que llega ya debería venir escopeado
                // (y si no, el filtro de más abajo lo recorta).
                if ((_phaseOrch == null || !_phaseOrch.IsActive))
                {
                    var byObject = GroupActionsByObject(actions);
                    if (byObject.Count >= 2)
                    {
                        var autoPhases = BuildPhasesFromActions(actions, _language);
                        var autoPlanId = Guid.NewGuid().ToString("N");
                        // Mismo mecanismo que ProposePhasesForTerminal: si el modelo llamó validate_plan
                        // (en vez de propose_phases) desde el Chat, igual guardamos acá el plan real para
                        // que ProcessPrompt arme la tarjeta con botones sin depender de que la respuesta
                        // final del modelo lo relaye bien — bug real, verificado en log: el modelo agregó
                        // una acción inventada ("question") en su respuesta y el plan validado se perdió
                        // porque este camino (a diferencia de propose_phases) no llenaba _pendingChatPhasePlan.
                        if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                            _pendingChatPhasePlan = autoPhases;
                        _proposedPhasePlans[autoPlanId] = autoPhases;
                        Log.Info($"[GxBrain/Phase] Terminal: auto-detectadas {autoPhases.Count} fase(s) ({byObject.Count} objetos) en validate_plan. planId={autoPlanId}.");
                        // Acá GxBrain ya tiene las acciones reales de cada fase (las derivó de ellas), así
                        // que se puede mostrar el código formateado de cada una en el mismo momento en que
                        // se propone el plan — no hace falta esperar a que se confirme cada fase por separado.
                        return FormatAutoPhasesText(autoPlanId, autoPhases, byObject, _language);
                    }
                }

                // Con una fase activa (iniciada desde Chat o desde Terminal), solo se valida lo que
                // corresponde a la fase actual — mismo criterio que usa ProcessPrompt en Chat.
                string scopeNote = "";
                actions = FilterActionsToCurrentPhase(actions, ref scopeNote);
                if (actions.Count == 0)
                    return Msg.ActionsNotInCurrentPhase(_language, _phaseOrch?.CurrentPhaseIndex, _phaseOrch?.TotalPhases,
                        string.Join(", ", _phaseOrch?.CurrentPhase?.ObjectNames ?? new System.Collections.Generic.List<string>()));

                var vc        = ValidateAndCorrect(actions, "");
                var corrected = vc.Item1;
                var expl      = vc.Item2;

                if (corrected.Count == 0)
                    return Msg.PlanRejected(_language, expl);

                // Descartar cualquier plan pendiente de un intento anterior de ESTA MISMA edición — el
                // modelo suele iterar varias veces (validate_plan repetido) hasta llegar a la versión que
                // realmente quiere dar. Bug real, reproducido: el modelo iteró 9 veces la modificación de
                // P_Impuesto, cada vez mejor; el usuario terminó aprobando el planId del PRIMER intento
                // (peor, sin comentarios, con el % hardcodeado) porque seguía siendo una tarjeta válida,
                // y set_part_content pisó por completo el código bueno que ya existía.
                InvalidateSupersededPlans(corrected);

                var planId = Guid.NewGuid().ToString("N");
                _validatedPlans[planId] = corrected;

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
                // X-GxBrain-Origin) — usarlo acá para mandar SOLO la instrucción que corresponde.
                if (string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase))
                {
                    // Bug real, reproducido: el modelo entendía que debía "esperar la aprobación" del
                    // usuario en un turno futuro antes de mandar las acciones, y mandaba "actions":[]
                    // (vacío) a propósito — pese a que la instrucción ya le daba el JSON armado con las
                    // acciones adentro. Estas 'actions' SON la propuesta con botones (no hay un paso
                    // separado después) — GxBrain arma la tarjeta Aprobar/Rechazar a partir de ESTE
                    // array. Explicitarlo para que no lo confunda con el flujo de Terminal (donde sí
                    // espera un "sí" en texto y recién ahí llama apply_plan).
                    sb.AppendLine("Respondé con este JSON EXACTO — copiá el array 'actions' TAL CUAL, no lo dejes vacío. " +
                        "Estas acciones SON la propuesta: el chat las muestra al usuario con botones Aprobar/Rechazar automáticamente. " +
                        "No hay un paso separado donde vos esperás un 'sí' en texto y recién ahí las mandás — mandalas YA, en esta misma respuesta. " +
                        "El JSON no se ve en pantalla, solo 'explanation':");
                    sb.AppendLine("{\"actions\":" + actionsJson + ",\"explanation\":\"...explicación del plan...\"}");
                }
                else
                {
                    sb.AppendLine("Copiá TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO los bloques ```genexus completos tal cual — NO los resumas, NO los parafrasees, NO apliques tono/personaje dentro de esa sección (el tono va solo en tu saludo o pregunta final, fuera del plan). Sin JSON. Preguntá si aprueba en texto plano.");
                }
                sb.AppendLine();
                sb.AppendLine("Si el usuario aprueba, action: aplicar el plan con planId=\"" + planId + "\". Si rechaza, no hagas nada.");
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
                // vacío" sobre un objeto inexistente y fallando al aplicar). Cortar acá, antes de decidir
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

        // propose_phases: el LLM externo (opencode) ya decidió cómo trocear su propio pedido. Acá solo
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
            sb.AppendLine("Copiá TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, sin resumir ni parafrasear, sin aplicar tono/personaje dentro de ella. " +
                           "Si el usuario aprueba, llamá confirm_phases con planId=\"" + planId + "\". " +
                           "Tras confirmar, trabajá SOLO los objetos de la fase 1 (validate_plan/apply_plan como siempre — " +
                           "si volvés a mandar el plan completo, GxBrain filtra solo por los objetos de la fase actual); " +
                           "para avanzar de fase no hace falta nada especial, el sistema avanza solo al aplicar. " +
                           "Si el usuario rechaza, no hagas nada — el plan expira solo.");
            return sb.ToString();
        }

        // Igual que FormatProposedPhasesText(auto:true), pero con el código real de cada fase debajo de su
        // descripción — acá, a diferencia de propose_phases (donde el modelo describe fases que todavía no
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
            sb.AppendLine("Copiá TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO todos los bloques ```genexus completos de cada fase tal cual — NO los resumas, NO los reemplaces por una tabla ni una descripción corta, NO apliques tono/personaje dentro de esa sección (el tono va solo en tu saludo o pregunta final, fuera del plan y del código). " +
                           "Si el usuario aprueba, llamá confirm_phases con planId=\"" + planId + "\". " +
                           "Tras confirmar, trabajá SOLO los objetos de la fase 1 (validate_plan/apply_plan como siempre — " +
                           "si volvés a mandar el plan completo, GxBrain filtra solo por los objetos de la fase actual); " +
                           "para avanzar de fase no hace falta nada especial, el sistema avanza solo al aplicar. " +
                           "Si el usuario rechaza, no hagas nada — el plan expira solo.");
            return sb.ToString();
        }

        // Agrupa 'actions' por objeto (mismo criterio que GroupActionsByObject) y arma una PhaseDefinition
        // por objeto, en el orden en que aparecen. Equivalente determinístico, sin LLM, del criterio "2+
        // objetos" que PhaseDetector.ShouldUsePhases aplica en el Chat sobre el texto del prompt — acá se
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
        // N objeto(s) por fase" pero puede ignorarla (sobre todo modelos free) — acá se garantiza en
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
                    result.Add(new PhaseDefinition
                    {
                        Description = p.Description + " (" + string.Join(", ", chunk) + ")",
                        ObjectNames = chunk,
                        Scope       = p.Scope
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
                Log.Info($"[GxBrain/Phase] {phases.Count} fase(s) iniciadas vía confirm_phases (origin={origin}).");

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
                if (_phaseOrch == null || !_phaseOrch.IsActive) return Msg.NoPhasePlanToCancel(_language);
                var reverted = _phaseOrch.RollbackAllPhases(_session, _toolsWrapper);
                return Msg.PhasesReverted(_language, reverted);
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] AbortPhasesForTerminal.", ex);
                return Msg.ErrorCancellingPhasePlan(_language, ex.Message);
            }
        }

        // ── Flujo de plan desde el CHAT (no bloquea el panel) ────────────────────

        private static bool IsPlanTool(string tool)      => IsApplyPlanTool(tool) || IsValidatePlanTool(tool);
        private static bool IsApplyPlanTool(string tool)
            => string.Equals(ToolNameNormalizer.Normalize(tool), "apply_plan", StringComparison.OrdinalIgnoreCase);
        private static bool IsValidatePlanTool(string tool)
            => string.Equals(ToolNameNormalizer.Normalize(tool), "validate_plan", StringComparison.OrdinalIgnoreCase);

        // Clave de "plan ya aplicado": por CONTENIDO del plan (sirve igual para chat y terminal).
        private static string AppliedKey(System.Collections.Generic.List<ToolCallEntry> actions)
            => "applied:" + CacheRepository.ComputeHash(
                   JsonConvert.SerializeObject(actions ?? new System.Collections.Generic.List<ToolCallEntry>(), Formatting.None));

        // ¿Este plan ya se aplicó antes? Se registra en la tabla de caché, así persiste entre sesiones.
        private bool PlanAlreadyApplied(System.Collections.Generic.List<ToolCallEntry> actions, out string savedResult)
        {
            savedResult = null;
            if (_cache == null) return false;
            try { return _cache.TryGet(AppliedKey(actions), out savedResult) && !string.IsNullOrEmpty(savedResult); }
            catch (Exception ex) { Log.Warn("[GxBrain] PlanAlreadyApplied: " + ex.Message); return false; }
        }

        // Marca un plan como aplicado (con su resultado limpio) para no reaplicarlo en el futuro.
        private void MarkPlanApplied(System.Collections.Generic.List<ToolCallEntry> actions, string resultText)
        {
            if (_cache == null) return;
            try { _cache.Set(AppliedKey(actions), string.IsNullOrEmpty(resultText) ? Msg.PlanApplied(_language) : resultText); }
            catch (Exception ex) { Log.Warn("[GxBrain] MarkPlanApplied: " + ex.Message); }
        }

        // Guarda el resultado limpio asociado al prompt (+ estado aplicado), para que repetir el mismo
        // mensaje salga del caché mostrando el texto y los badges correctos.
        private void CachePromptResult(string prompt, string cleanText, bool? applied)
        {
            if (_cache == null || string.IsNullOrEmpty(prompt)) return;
            var key = CacheRepository.ComputeHash((_session.KbPath ?? "") + "|" + (_session.EnvironmentPath ?? "") + "|" + (_session.SessionId ?? "") + "|" + (_model ?? "") + "|" + (prompt ?? ""));
            try { _cache.Set(key, PackCache(cleanText ?? "", applied)); }
            catch (Exception ex) { Log.Warn("[GxBrain] CachePromptResult: " + ex.Message); }
        }

        // El valor cacheado guarda el TEXTO limpio + el estado aplicado (interno, NUNCA se muestra crudo).
        // 'a': "n" = sin estado (informativa); "y" = aplicado; "x" = no aplicado.
        private static string PackCache(string cleanText, bool? applied)
        {
            var a = applied == null ? "n" : (applied.Value ? "y" : "x");
            return new JObject { ["_gxc"] = 1, ["t"] = cleanText ?? "", ["a"] = a }.ToString(Formatting.None);
        }

        // Lee un valor cacheado. Soporta el formato nuevo (_gxc), el panelJson viejo (explanation) y texto plano.
        private static (string Text, bool? Applied) UnpackCache(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return (stored, null);
            var t = stored.TrimStart();
            if (t.StartsWith("{"))
            {
                try
                {
                    var jo = JObject.Parse(t);
                    if (jo["_gxc"] != null)
                    {
                        var a = (string)jo["a"];
                        bool? applied = a == "y" ? true : (a == "x" ? (bool?)false : null);
                        return ((string)jo["t"] ?? "", applied);
                    }
                }
                catch { /* no era nuestro formato */ }
            }
            // Formato viejo (panelJson) o texto plano → limpiar y sin estado.
            return (SanitizeHistoryText(stored), null);
        }

        // El modelo devolvió validate_plan / apply_plan como acción del envelope. RESUELVE las acciones YA
        // VALIDADAS para mostrarlas en el chat con botones (NO aplica acá; aplica HandleApprove al confirmar).
        // Devuelve (acciones, explicación). validate_plan o sin plan → lista vacía + texto informativo.
        private (System.Collections.Generic.List<ToolCallEntry>, string) ResolvePlanActionsForChat(ToolCallEntry planAction)
        {
            var tool     = ToolNameNormalizer.Normalize(planAction.Tool);
            var argsJson = JsonConvert.SerializeObject(planAction.Parameters ?? new System.Collections.Generic.Dictionary<string, object>(), Formatting.None);
            var empty    = new System.Collections.Generic.List<ToolCallEntry>();

            // validate_plan en el envelope: validar y mostrar el plan como texto (informativo, sin botones).
            // origin="chat" fijo: este camino SOLO se usa desde ResolvePlanActionsForChat (el Chat).
            if (IsValidatePlanTool(tool))
                return (empty, SanitizeHistoryText(ValidatePlanForTerminal(argsJson, callerOrigin: "chat")));

            // apply_plan: resolver las acciones (por planId guardado o inline).
            string planId = null;
            try { planId = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["planId"]; }
            catch { /* sin planId */ }

            System.Collections.Generic.List<ToolCallEntry> actions;
            if (!string.IsNullOrWhiteSpace(planId) && _validatedPlans.TryGetValue(planId, out var stored))
                actions = stored;
            else
                actions = ExtractActionsFromArgs(argsJson);

            if (actions == null || actions.Count == 0)
                return (empty, Msg.PlanAlreadyExecutedOrExpired(_language));

            // Validar/corregir antes de mostrar el plan al usuario.
            var vc = ValidateAndCorrect(actions, "");
            if (vc.Item1.Count == 0)
                return (empty, Msg.PlanFailedValidation(_language, vc.Item2));

            return (vc.Item1, vc.Item2);
        }

        // Aplica un plan YA validado. CREATE → ejecuta directo. MODIFY/DELETE → diff (bloqueante) y aplica al aprobar.
        private ToolResult ApplyPlanCore(System.Collections.Generic.List<ToolCallEntry> actions, bool isCreate)
        {
            if (_readonly) return ToolResult.Fail(Msg.ReadOnlyModeActiveDisable(_language));
            if (_execEngine == null) return ToolResult.Fail(Msg.WritePipelineNotInitialized(_language));
            if (actions == null || actions.Count == 0) return ToolResult.Ok(new { applied = false, message = Msg.NoActionsToApply(_language) });

            // Ver comentario igual en ApplyPlanForTerminal: el DryRun previo prueba contra un objeto
            // temporal, no contra el real — un plan que toca un objeto inexistente sin crearlo pasa el
            // DryRun igual mostrando "ejecutable" y termina en diff/ejecución rota. Cortar acá cubre
            // TODOS los que llaman a ApplyPlanCore (FlushPendingBatch incluido), no solo el llamador directo.
            if (PhaseActionsMissingCreate(actions))
                return ToolResult.Fail(Msg.PlanMissingCreateShort(_language));

            // Nota: la caché / "ya aplicado" es SOLO del chat de GeneXus. En el terminal opencode ya maneja
            // eso por su cuenta, así que acá no se aplica ningún guard ni marcado de caché.
            // Regla del proyecto: CREATE nunca lleva diff (no hay "antes" que comparar). MODIFY/DELETE
            // sí. La aprobación de un CREATE pasa por la tarjeta de plan del chat (ver ApplyPlanForTerminal:
            // ya no llega acá sin que el usuario haya aprobado esa tarjeta primero).
            ToolResult result;
            string appliedMsg;
            if (isCreate || IsDirectExecuteOnly(actions))
            {
                var exec = _execEngine.Execute(_session, actions);
                if (exec.Success) TryOpenAffectedObjects(actions);
                appliedMsg = isCreate
                    ? Msg.CreatedTools(_language, string.Join(", ", exec.ExecutedTools))
                    : Msg.ChangesApplied(_language);
                result = exec.Success
                    ? ToolResult.Ok(new { applied = true, message = appliedMsg })
                    : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
            }
            else
            {
                // Un diff por objeto, construido SOLO con las acciones de ESE objeto — antes se armaban
                // todos los diffs juntos y se filtraban después comparando objectType como string. Si una
                // acción del objeto traía objectType vacío (el modelo lo omite a veces) y otra del MISMO
                // objeto sí lo traía, el filtro nunca matcheaba y el panel se abría con 0 diffs ("diff
                // vacío") aunque el cambio propuesto fuera real y sustancial.
                var groups = GroupActionsByObject(actions);
                ToolResult finalResult = null;
                foreach (var kv in groups)
                {
                    var objActions = kv.Value;
                    var objName = kv.Key.objName;
                    var objType = ResolveObjectTypeIfEmpty(objName, kv.Key.objType, objActions);
                    var objDiffs = DiffBuilder.MergeByObject(_diffBuilder != null
                        ? _diffBuilder.Build(_session, objActions)
                        : Enumerable.Empty<DiffResult>());
                    finalResult = ShowDiffBlocking(objName, objType, objDiffs, objActions);
                }
                result = finalResult ?? ToolResult.Ok(new { applied = true });
                appliedMsg = Msg.ChangesApplied(_language);
            }

            // Sin esto, cuando el modelo aplica vía apply_plan (MCP directo, camino Terminal) en vez de
            // los botones del chat, la fase se aplicaba de verdad a la KB pero el orquestador nunca se
            // enteraba — seguía esperando un plan que ya se había ejecutado y terminaba abortando/
            // revirtiendo un trabajo que en realidad había salido bien.
            if (result != null && result.Success)
                TryAdvancePhaseAfterApply(actions, appliedMsg);
            return result;
        }

        // Muestra el diff en GeneXus y BLOQUEA hasta que el usuario apruebe o rechace (camino Terminal).
        // Al aprobar → ejecuta y aplica a la KB. Al rechazar → no toca nada.
        private ToolResult ShowDiffBlocking(string objName, string objType,
            System.Collections.Generic.List<DiffResult> diffs, System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (_diffInProgress)
            {
                Log.Warn("[GxBrain] ShowDiffBlocking — ya hay un diff en curso, rechazando segunda llamada.");
                return ToolResult.Fail(Msg.DiffAlreadyPending(_language));
            }
            _diffInProgress = true;
            try
            {
            var ui = GxBrainPackage.UiSyncContext;
            ToolResult outcome = null;
            GxBrainDiffPanel diffPanel = null;
            var done = new ManualResetEventSlim(false);
            // Set() seguro: el usuario puede aprobar/rechazar DESPUÉS del timeout (done ya liberado).
            Action safeSet = () => { try { done.Set(); } catch (ObjectDisposedException) { } };
            Action show = () =>
            {
                try
                {
                    Log.Info($"[GxBrain] ShowDiffBlocking.show en thread={Thread.CurrentThread.ManagedThreadId} (UI esperado={GxBrainPackage.UiThreadId}).");
                    if (_currentDiffPanel != null)
                    {
                        try { UIServices.ToolWindows.CloseToolWindow(_currentDiffPanel.Id); }
                        catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking ClosePrev: " + ex.Message); }
                        _currentDiffPanel = null;
                    }
                    var panel = new GxBrainDiffPanel(objName ?? Msg.ObjectsLabel(_language), objType ?? "", diffs, _readonly);
                    diffPanel = panel;
                    _currentDiffPanel = panel;
                    panel.OnApproved = () =>
                    {
                        _currentDiffPanel = null;
                        if (_readonly) { outcome = ToolResult.Fail(Msg.ReadOnlyModeActive(_language)); safeSet(); return; }
                        try
                        {
                            var exec = _execEngine.Execute(_session, actions);
                            outcome = exec.Success
                                ? ToolResult.Ok(new { applied = true, message = Msg.UserApprovedDiff(_language, string.Join(", ", exec.ExecutedTools)) })
                                : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
                            // Solo postear al panel de Chat si este diff lo disparó el motor embebido de
                            // Chat (turno en curso). Si vino de Terminal, no hay turno de Chat activo y no
                            // corresponde escribir nada en ese panel.
                            if (_chatTurnActive)
                            {
                                PostFirst(exec.Success
                                    ? Msg.ChangesAppliedCheck(_language, string.Join(", ", exec.ExecutedTools))
                                    : Msg.ErrorApplyingCross(_language, (exec.Error ?? "") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : "")));
                                if (exec.Success) PostActionSummary(actions);
                            }
                            if (exec.Success) TryOpenAffectedObjects(actions);
                        }
                        catch (Exception ex)
                        {
                            Log.Error("[GxBrain] ShowDiffBlocking OnApproved.", ex);
                            outcome = ToolResult.Fail(ex.Message);
                        }
                        finally { safeSet(); }
                    };
                    panel.OnRejected = () =>
                    {
                        _currentDiffPanel = null;
                        outcome = ToolResult.Ok(new { applied = false, message = Msg.UserRejectedDiff(_language) });
                        if (_chatTurnActive) PostFirst(Msg.ChangesRejected(_language));
                        safeSet();
                    };
                    UIServices.ToolWindows.AddMdiToolWindow(panel, true);
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] ShowDiffBlocking.", ex);
                    outcome = ToolResult.Fail(Msg.CouldNotOpenDiff(_language, ex.Message));
                    safeSet();
                }
            };
            DispatchToUi(ui, show);

            done.Wait();
            try { done.Dispose(); } catch { }

            if (diffPanel != null)
            {
                DispatchToUi(ui, () =>
                {
                    try { diffPanel.CloseWebView(synchronous: true); }
                    catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking CloseWebView: " + ex.Message); }
                    try { UIServices.ToolWindows.CloseToolWindow(diffPanel.Id); }
                    catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking CloseToolWindow: " + ex.Message); }
                });
            }

            return outcome ?? ToolResult.Fail(Msg.NoDiffResult(_language));
            }
            finally { _diffInProgress = false; }
        }

        // Agrupa los diffs por OBJETO (una pestaña por objeto). Si un objeto cambia varias parts,
        // se apilan en la misma pestaña con un encabezado por part.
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

        private string DescribeAction(ToolCallEntry a)
        {
            var friendly = DescribeActionFriendly(a);
            if (friendly != null) return friendly;
            var on   = string.Empty;
            var extra = string.Empty;
            if (a?.Parameters != null)
            {
                if (a.Parameters.TryGetValue("objectType", out var t) && t != null) on += t + ":";
                if (a.Parameters.TryGetValue("objectName", out var n) && n != null) on += n.ToString();

                if (a.Parameters.TryGetValue("partName", out var p) && p != null)
                    extra = " (" + Msg.PartLabel(_language, p.ToString()) + ")";
                else if (a.Parameters.TryGetValue("eventName", out var e) && e != null) extra = Msg.EventLabel(_language, e);
                else if (a.Parameters.TryGetValue("variableName", out var v) && v != null) extra = " (&" + v + ")";
                else if (a.Parameters.TryGetValue("attributeName", out var at) && at != null) extra = " (" + at + ")";
            }
            return (Msg.GenericActionLabel(_language) + " " + on + extra).Trim();
        }

        private string DescribeActionFriendly(ToolCallEntry a)
        {
            if (a?.Parameters == null) return null;
            if (_toolsWrapper != null)
            {
                var tool = _toolsWrapper.GetTool(a.Tool);
                if (tool != null)
                    return tool.DescribeAction(a.Parameters);
            }
            if (a.Parameters.TryGetValue("objectName", out var on) && on != null)
                return Msg.ModifyObjectLabel(_language, on.ToString());
            return Msg.GenericActionLabel(_language);
        }

        private string SerializePlanActions(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return null;

            foreach (var a in actions)
            {
                if (a?.Parameters != null && !a.Parameters.ContainsKey("objectType"))
                {
                    var tool = _toolsWrapper?.GetTool(a.Tool);
                    var types = tool?.ApplicableTypes;
                    if (types != null && types.Count == 1)
                        a.Parameters["objectType"] = types[0];
                }
            }

            var enriched = actions.Select(a => new
            {
                tool = a.Tool,
                parameters = a.Parameters,
                displaySummary = DescribeActionFriendly(a)
            }).ToList();
            return JsonConvert.SerializeObject(enriched, Formatting.None);
        }

        private static string ResultMessage(ToolResult r)
        {
            try { return (string)JObject.Parse(JsonConvert.SerializeObject(r.Data))["message"]; }
            catch { return null; }
        }

        // Ejecuta directo (sin aprobación/diff) las actions que son de LECTURA y devuelve solo las de ESCRITURA.
        // Defensa ante el LLM que pone lecturas (ej. open_kb_objects) en el plan: abrir/leer no necesita aprobación.
        private System.Collections.Generic.List<ToolCallEntry> ExecuteReadsKeepWrites(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var writes = new System.Collections.Generic.List<ToolCallEntry>();
            if (actions == null) return writes;
            if (_toolsWrapper == null) return actions;   // pipeline aún no listo: no filtrar

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = ToolNameNormalizer.Normalize(a.Tool);
                // Las tools sintéticas del plan (validate_plan / apply_plan) NO están en el registro:
                // no son lecturas. Hay que preservarlas para que ProcessPrompt las rutee al flujo de plan.
                if (IsPlanTool(tool) || _toolsWrapper.IsWriteTool(tool))
                {
                    a.Tool = tool;
                    writes.Add(a);
                }
                else
                {
                    Log.Info($"[GxBrain] ExecuteReadsKeepWrites: '{tool}' tratada como lectura (IsWriteTool=false) — se ejecuta inline y se descarta del plan.");
                    try { _toolsWrapper.Invoke(tool, a.Parameters ?? new System.Collections.Generic.Dictionary<string, object>(), _session); }
                    catch (Exception ex) { Log.Warn("[GxBrain] lectura inline '" + tool + "' falló: " + ex.Message); }
                }
            }
            return writes;
        }

        // Texto del último pedido de usuario persistido (turno inmediatamente anterior). Se usa para que
        // un follow-up corto ("procesalo", "dale", "hazlo") herede el contexto al detectar fases —
        // sin esto, PhaseDetector solo ve el texto literal del follow-up y nunca dispara.
    }
}
