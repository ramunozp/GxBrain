using GxBrain.Core.Validation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GxBrain.Core.Guided;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    // Solo lectura: GxBrain lee, valida, guía y revisa la KB, pero no escribe nada en ella. Las escrituras se
    // rechazan en el envoltorio de tools (ReadOnlyToolPolicy); aquí van los pasos de la guía y la revisión.
    public partial class GxBrainCoordinator
    {

        // Estado por plan de la guía con solo lectura (instancia, no estático).
        private readonly GuidedReviewFlow _guidedFlow = new GuidedReviewFlow();

        /// <summary>Clave del plan guiado: su planId, o un hash estable de las acciones si llegó en línea.</summary>
        private static string GuidedKey(string planId, IList<ToolCallEntry> actions)
            => GuidedPlanKey.Of(planId, actions);

        private ToolResult ReadForGuide(string tool, Dictionary<string, object> args)
            => _toolsWrapper == null
                ? ToolResult.Fail("KB no disponible.")
                : _toolsWrapper.Invoke(tool, args, _session);

        /// <summary>Código actual de la parte que la acción cambia, para el «Antes» de la guía. Null si no se puede leer.</summary>
        private string CurrentTextForGuide(ToolCallEntry action)
        {
            var part = GuidedParams.Str(action, "partName");
            var name = ActionTarget.NameOf(action);
            if (string.IsNullOrWhiteSpace(part) || string.IsNullOrWhiteSpace(name)) return null;
            var args = new Dictionary<string, object>
            {
                ["objectName"] = name,
                ["partName"] = part
            };
            var type = GuidedParams.Str(action, "objectType");
            if (!string.IsNullOrWhiteSpace(type)) args["objectType"] = type;
            var result = ReadForGuide("get_part_content", args);
            if (result == null || !result.Success || result.Data == null) return null;
            var data = JToken.FromObject(result.Data);
            var content = data["content"] ?? data["source"];
            return content != null && content.Type == JTokenType.String ? content.Value<string>() : null;
        }

        /// <summary>Apply con solo lectura: primera vez la guía; después la revisión leyendo la KB. Devuelve solo el texto.</summary>
        private string ReadOnlyApplyText(string planId, IList<ToolCallEntry> actions, bool confirmed = false)
            => ReadOnlyApplyResult(planId, actions, confirmed).Text;

        /// <summary>
        /// Igual que ReadOnlyApplyText, pero devuelve el resultado completo (tipo y si solo queda lo no comprobable),
        /// para que el panel sepa si la tarjeta se quita o si el botón pasa a «Ya lo hice, revisar».
        /// </summary>
        private GuidedApplyResult ReadOnlyApplyResult(string planId, IList<ToolCallEntry> actions, bool confirmed)
        {
            var result = _guidedFlow.Apply(GuidedKey(planId, actions), actions, _language, CurrentTextForGuide, ReadForGuide, confirmed,
                GuidedPhaseLine(actions));
            // Ya revisado como completo: solo el texto; no vuelve a marcar el plan ni a avanzar la fase.
            if (result.Kind != GuidedApplyKind.Complete) return result;

            // Revisión completa: el plan queda marcado como aplicado (repetir apply_plan no vuelve a dar la guía).
            var done = (actions ?? new List<ToolCallEntry>()).ToList();
            MarkPlanApplied(done, result.Text);
            result.Text = result.Text + AdvancePhaseAfterGuidedReview(done);
            return result;
        }

        /// <summary>Encabezado de fase de la guía: en qué fase va y cuántos objetos hay que hacer en ella. Null si no hay fases activas.</summary>
        private string GuidedPhaseLine(IList<ToolCallEntry> actions)
        {
            if (_phaseOrch == null || !_phaseOrch.IsActive) return null;
            var targets = TouchedTargets.Of(actions);
            return GuidedReadOnlyTexts.PhaseLine(_language, _phaseOrch.CurrentPhaseIndex, _phaseOrch.TotalPhases,
                targets.Objects.Count, targets.Attributes.Count);
        }

        /// <summary>Respuesta del botón del chat con solo lectura: el panel lee «readOnly» para decidir qué mostrar.</summary>
        private string ReadOnlyApproveJson(GuidedApplyResult r)
        {
            string state = r.Kind == GuidedApplyKind.Guide ? "guided"
                : r.Kind == GuidedApplyKind.Pending ? "pending"
                : "complete";
            return JsonConvert.SerializeObject(new
            {
                ok = true,
                needsContinuation = false,
                explanation = r.Text,
                readOnly = state,
                reviewLabel = GuidedReadOnlyTexts.ReviewButton(_language)
            });
        }

        /// <summary>
        /// Plan guiado terminado (revisión completa o todo ya en la KB): si hay fases activas, avanza la fase igual
        /// que tras una aplicación real. Devuelve el estado de fases para añadir al texto (vacío si no hay fase).
        /// </summary>
        private string AdvancePhaseAfterGuidedReview(List<ToolCallEntry> done)
        {
            if (_phaseOrch == null || !_phaseOrch.IsActive) return string.Empty;
            TryAdvancePhaseAfterApply(done, string.Empty);
            var phaseState = DescribePhaseState();
            return string.IsNullOrEmpty(phaseState) ? string.Empty : "\n\n" + phaseState;
        }

        /// <summary>
        /// Plan guiado sin solo lectura y sin acciones pendientes: todo lo del plan ya estaba en la KB (lo hizo el usuario
        /// a mano). Se marca como aplicado y la fase avanza, igual que en la revisión completa.
        /// </summary>
        private string CompleteGuidedPlanFromKb(string planId, List<ToolCallEntry> original, int alreadyInKb)
        {
            ForgetGuidedPlan(planId);
            var done = (original ?? new List<ToolCallEntry>()).ToList();
            var text = GuidedReadOnlyTexts.Skipped(_language, alreadyInKb) + "\n" + Core.Localization.Msg.ReviewComplete(_language);
            MarkPlanApplied(done, text);
            return text + AdvancePhaseAfterGuidedReview(done);
        }

        /// <summary>Validate con solo lectura: sin DryRun (escribe temporales). Prevalidador + planId + lista por objeto.</summary>
        /// <param name="actions">Acciones ya filtradas por fase automática y por FilterActionsToCurrentPhase (ValidatePlanCore).</param>
        /// <param name="scopeNote">Aviso de alcance de la fase, si lo hubo.</param>
        /// <returns>El mismo bloque «PARA EL USUARIO» que la validación normal, con el encabezado de revisión.</returns>
        private string ValidateReadOnlyPlan(List<ToolCallEntry> actions, string callerOrigin, string scopeNote)
        {
            var preCheck = PlanPreValidator.Validate(actions, _toolsWrapper, _session);
            // «Ya existe» (R4) no rechaza con solo lectura: el usuario pudo hacer parte a mano. Se avisa qué ya está.
            var alreadyNames = new List<string>();
            foreach (var e in preCheck.Errors.Where(x => x.IsBlocking && x.Rule == "R4"))
            {
                if (e.ActionIndex < 0 || e.ActionIndex >= actions.Count) continue;
                var existingName = ActionTarget.NameOf(actions[e.ActionIndex]);
                if (existingName != null && !alreadyNames.Contains(existingName)) alreadyNames.Add(existingName);
            }
            if (preCheck.Errors.Any(x => x.IsBlocking && x.Rule != "R4"))
                return Msg.PlanRejected(_language, preCheck.FormatForLlm());

            // Mismo descarte que la validación normal (p. ej. la PK automática): de atrás para adelante para no correr índices.
            foreach (var stripIdx in preCheck.ActionsToStrip.Distinct().OrderByDescending(i => i))
                if (stripIdx >= 0 && stripIdx < actions.Count) actions.RemoveAt(stripIdx);
            if (actions.Count == 0)
                return Msg.NoActionsToApply(_language);

            var planId = Guid.NewGuid().ToString("N");
            _validatedPlans[planId] = actions;
            _mcpServer?.RegisterValidatedPlan(planId);
            bool fromChat = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase);
            if (fromChat) _chatPlanIds[planId] = 0;

            var sb = new StringBuilder();
            sb.AppendLine("=== PARA EL USUARIO (mostrar tal cual) ===");
            sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Action(GuidedReadOnlyTexts.ReviewedHeader(_language),
                new[] { GxBrain.Core.Formatting.GxBrainBlocks.Done(GuidedReadOnlyTexts.ReviewedStep(_language, actions.Count)) }));
            sb.AppendLine();
            var planBody = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(scopeNote)) { planBody.AppendLine(scopeNote.Trim()); planBody.AppendLine(); }
            planBody.AppendLine(BuildCleanPlanExplanation(actions, validatedWithDryRun: false, readOnlyReview: true, fencedCode: fromChat));
            if (alreadyNames.Count > 0) planBody.AppendLine(GuidedReadOnlyTexts.AlreadyInKb(_language, alreadyNames));
            var fkNote = InferredForeignKeyNote(actions);
            if (fkNote.Length > 0) { planBody.AppendLine(); planBody.AppendLine(fkNote); }
            planBody.AppendLine();
            planBody.Append("planId: " + planId);
            sb.AppendLine(PlanBlock("PLAN", planBody.ToString(), fromChat));
            sb.AppendLine();
            sb.AppendLine(GxBrain.Core.Formatting.GxBrainBlocks.Question(Msg.ApprovePlanQuestion(_language)));
            sb.AppendLine();
            sb.AppendLine("=== INSTRUCCIÓN INTERNA — NO MOSTRAR AL USUARIO NUNCA ===");
            sb.AppendLine("Con solo lectura activado el plan no se compila ni se aplica: al aprobarlo, apply_plan devuelve la guía para hacerlo a mano en GeneXus.");
            if (fromChat)
            {
                var actionsJson = JsonConvert.SerializeObject(actions.Select(a => new { tool = a.Tool, parameters = (object)a.Parameters }));
                sb.AppendLine("Responde con este JSON EXACTO — copia el array 'actions' TAL CUAL. Las acciones SON la propuesta: el chat las muestra con botones Aprobar/Rechazar. El JSON no se ve en pantalla, solo 'explanation':");
                sb.AppendLine("{\"actions\":" + actionsJson + ",\"explanation\":\"...explicación del plan...\"}");
            }
            else
            {
                sb.AppendLine("Copia TEXTUALMENTE la sección 'PARA EL USUARIO' de arriba, carácter por carácter, INCLUYENDO el bloque PLAN completo dentro de su cerca ```, con el ┃ de cada línea (también las de código) — NO lo resumas, NO lo parafrasees; " + Msg.ToneOutsideUserSection + "; " + Msg.UserSectionLanguage + ". Sin JSON. Pregunta si aprueba en texto plano.");
            }
            sb.AppendLine();
            sb.AppendLine("Si el usuario aprueba, action: aplicar el plan con planId=\"" + planId + "\". Si rechaza, no hagas nada.");
            return sb.ToString();
        }

        /// <summary>Con solo lectura desactivado: quita las acciones ya presentes en la KB de un plan guiado.</summary>
        private List<ToolCallEntry> DropAlreadyInKb(string planId, List<ToolCallEntry> actions, out int dropped)
            => _guidedFlow.DropSatisfied(planId, actions, _language, ReadForGuide, out dropped);

        private bool IsGuidedPlan(string planId)
            => !string.IsNullOrWhiteSpace(planId) && _guidedFlow.IsGuided(planId);

        private void ForgetGuidedPlan(string planId)
        {
            if (!string.IsNullOrWhiteSpace(planId)) _guidedFlow.Forget(planId);
        }

        /// <summary>Aprobación en el chat con solo lectura: entrega la guía en vez de un error.</summary>
        private string ApproveReadOnly(string actionsJson)
        {
            List<ToolCallEntry> actions;
            try { actions = ParseActions(actionsJson); }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] Aprobación con solo lectura: acciones inválidas: " + ex.Message);
                return ApproveJson(false, "Acciones inválidas: " + ex.Message);
            }
            if (actions == null || actions.Count == 0)
                return ApproveJson(true, Msg.NoActionsToApply(_language));
            var r = ReadOnlyApplyResult(null, actions, confirmed: false);
            // Solo queda lo que no se puede leer: el botón «Ya lo hice, revisar» es la confirmación del usuario.
            if (r.Kind == GuidedApplyKind.Pending && r.OnlyUnverifiable)
                r = ReadOnlyApplyResult(null, actions, confirmed: true);
            return ReadOnlyApproveJson(r);
        }

        /// <summary>
        /// Aviso y pregunta de solo lectura en cada get_context mientras no haya fases en curso. Sin compuerta:
        /// el modelo sabe si ya preguntó (la instrucción lo dice), y una sesión nueva siempre lo ve.
        /// </summary>
        private string TakeReadOnlyNotice()
        {
            if (!IsAgentReadOnly()) return null;
            if (_phaseOrch != null && _phaseOrch.IsActive) return null;
            return Msg.ReadOnlyNotice(_language) + "\n" +
                   GuidedReadOnlyTexts.NoticeInstruction(_language) + " " + Msg.ReadOnlyQuestion(_language);
        }
    }
}
