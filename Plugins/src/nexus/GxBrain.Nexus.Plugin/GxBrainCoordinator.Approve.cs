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
        private string HandleApprove(string actionsJson)
        {
            EnsureSettings();
            // Con solo lectura, aprobar entrega la guía (o la revisión) del plan; no se escribe nada.
            // La guía cierra el plan pendiente del chat: sin esto, bloquearía cualquier pedido nuevo.
            // La guía sigue registrada en _guidedFlow, así que «Ya lo hice, revisar» la retoma.
            if (_readonly)
            {
                ClearPendingPlan();
                return ApproveReadOnly(actionsJson);
            }
            ClearPendingPlan();   // el usuario decidió — deja de estar pendiente, se haya podido aplicar o no
            System.Collections.Generic.List<ToolCallEntry> actions;
            try { actions = ParseActions(actionsJson); }
            catch (Exception ex) { return ApproveJson(false, "Acciones inválidas: " + ex.Message); }

            Log.Info("[GxBrain/Approve] HandleApprove: " + actions?.Count + " acción(es) parseadas: " +
                     string.Join(", ", (actions ?? new System.Collections.Generic.List<ToolCallEntry>()).Select(a => a?.Tool ?? "?")));

            if (actions == null || actions.Count == 0)
                return ApproveJson(true, "Sin acciones para aplicar.");
            if (_execEngine == null)
                return ApproveJson(false, "Pipeline de escritura no inicializado.");

            // Punto de resolución de plan (D2/C7): el usuario ya decidió (aprobó) — los objetos de este
            // plan dejan de estar bloqueados por _pendingPlan (ya se limpió arriba). Re-despachar aquí
            // cualquier corrida de agente que hubiera quedado pospuesta esperando este objeto puntual.
            // Best-effort, nunca debe interrumpir la aplicación real del plan.
            try
            {
                foreach (var kv in GroupActionsByObject(actions).Keys)
                    if (!string.IsNullOrEmpty(kv.objName)) ReleaseAgentsWaitingForObject(kv.objType, kv.objName);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleApprove: ReleaseAgentsWaitingForObject falló: " + ex.Message); }

            // Defensa: si llegaron lecturas, ejecutarlas directo y dejar solo escrituras (sin diff por lecturas).
            actions = ExecuteReadsKeepWrites(actions);
            Log.Info("[GxBrain/Approve] Tras ExecuteReadsKeepWrites: " + actions.Count + " acción(es): " +
                     string.Join(", ", actions.Select(a => a?.Tool ?? "?")));
            if (actions.Count == 0)
                return ApproveJson(true, "Listo (no había cambios para aplicar).");

            // Plan que se guió con solo lectura y ahora se aprueba sin solo lectura (igual que en la terminal, ApplyPlanCore):
            // lo que ya está en la KB no se vuelve a crear, y si no queda nada la revisión se da por completa.
            var guidedKey = GuidedKey(null, actions);
            if (IsGuidedPlan(guidedKey))
            {
                var guidedOriginal = actions;
                actions = DropAlreadyInKb(guidedKey, actions, out int alreadyInKb);
                if (actions.Count == 0)
                    return ApproveJson(true, CompleteGuidedPlanFromKb(guidedKey, guidedOriginal, alreadyInKb));
            }

            // Guard: un plan ya aplicado no se reaplica (mismo criterio que el chat, por contenido del plan).
            if (PlanAlreadyApplied(actions, out var prevApplied))
                return ApproveJson(true, "Esto ya se aplicó antes, no se volvió a tocar la KB. " + (prevApplied ?? ""));

            // Ver comentario igual en ApplyPlanForTerminal/ApplyPlanCore: el DryRun previo valida contra
            // un objeto temporal, no contra el real — sin este chequeo, un plan que toca un objeto
            // inexistente sin crearlo terminaba mostrando un diff "antes vacío" y fallando al aplicar.
            if (FindObjectMissingCreate(actions, out var missingObject))
            {
                Log.Warn($"[GxBrain/Approve] PhaseActionsMissingCreate: falta '{missingObject}' — rechazado.");
                return ApproveJson(false, Msg.PlanMissingCreateForObject(_language, missingObject));
            }

            // CREATE (el plan crea el objeto) → sin diff, ejecuta directo.
            // DELETE puro → mismo trato: no hay "antes/después" que comparar, la confirmación ya
            // pasó por aquí (el usuario aprobó este plan) o por el parámetro 'confirm' de delete_object.
            bool isCreate = actions.Exists(a => string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase));
            bool directOnly = IsDirectExecuteOnly(actions);
            Log.Info($"[GxBrain/Approve] isCreate={isCreate} directOnly={directOnly} → " +
                     (isCreate || directOnly ? "ejecución directa" : "camino de diff"));
            if (isCreate || directOnly)
            {
                var exec = ExecuteAndTrack(actions);
                if (!exec.Success)
                    return ApproveJson(false, (exec.Error ?? "error") + (exec.RolledBack ? " — se revirtió todo." : ""));
                // Registrar qué objetos fueron creados o modificados en este plan para que los agentes
                // on_create sepan distinguir objetos nuevos de preexistentes.
                foreach (var a in actions)
                {
                    if (a?.Parameters == null) continue;
                    var objName = a.Parameters.TryGetValue("objectName", out var n) ? n?.ToString() : null;
                    var objType = a.Parameters.TryGetValue("objectType", out var t) ? t?.ToString() : null;
                    if (string.IsNullOrWhiteSpace(objName)) continue;
                    var actionType = string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase) ? "create"
                        : string.Equals(a.Tool, "delete_object", StringComparison.OrdinalIgnoreCase) ? "delete"
                        : "modify";
                    var key = AgentKeyOf(objType, objName);
                    PlanObjectActions[key] = actionType;
                }
                var okMsg = isCreate
                    ? "Creado: " + string.Join(", ", exec.ExecutedTools)
                    : "Eliminado: " + string.Join(", ", exec.ExecutedTools);
                MarkPlanApplied(actions, okMsg);
                // Bug real (2026-07-23, TarjetaCliente/AuditoriaSeguridad): este plan ya se aplicó con
                // éxito, pero si el modelo lo había validado antes con validate_plan (tool MCP durante
                // su propio turno de Chat), su entrada seguía viva en _validatedPlans — la condición (c)
                // de IsObjectLockedByActivePlan la interpreta como "plan validado, pendiente de aplicar" y
                // sigue bloqueando agentes autónomos sobre estos objetos aunque ya no haya nada pendiente.
                // Mismo patrón que InvalidateSupersededPlans (EngineHelpers.cs), reusado aquí para limpiar
                // por objeto en vez de por planId (HandleApprove no tiene el planId a mano en este punto).
                InvalidateSupersededPlans(actions);
                InvalidateAgentPlanHashes(actions);
                TryOpenAffectedObjects(actions);
                TriggerAgentsForAppliedActions(actions);
                PostActionSummary(actions);
                TryAdvancePhaseAfterApply(actions, okMsg);
                return ApproveJson(true, okMsg);
            }

            // MODIFY/DELETE → un diff por objeto, construido SOLO con las acciones de ESE objeto (ver
            // comentario igual en ApplyPlanCore: filtrar por objectType-como-string después de armar
            // todos los diffs juntos rompía cuando una acción del objeto traía objectType vacío).
            // Un diff por vez, EN SERIO bloqueante — sin esto, un plan con varios objetos disparaba
            // varias ventanas de diff casi juntas (ShowDiffPanel no bloquea) y cada una nueva cerraba
            // a la anterior antes de que el usuario pudiera verla ("el diff está vacío").
            var groups = DeleteBatch.MergeGroups(GroupActionsByObject(actions));
            // El avance de fase se evalúa una vez, con todo lo aprobado, al terminar los diffs.
            var appliedActions = new System.Collections.Generic.List<ToolCallEntry>();
            foreach (var kv in groups)
            {
                var objActions = kv.Value;
                var objName = kv.Key.objName;
                var objType = ResolveObjectTypeIfEmpty(objName, kv.Key.objType, objActions);
                var objDiffs = DiffBuilder.MergeByObject(_diffBuilder != null
                    ? _diffBuilder.Build(_session, objActions)
                    : Enumerable.Empty<DiffResult>());
                var diffResult = ShowDiffBlocking(objName, objType, objDiffs, objActions);
                bool wasApplied = false;
                try { wasApplied = diffResult?.Data != null && (bool)(JObject.FromObject(diffResult.Data)["applied"] ?? false); }
                catch (Exception ex) { Log.Warn($"[GxBrain] Resultado de '{objName}' sin la forma esperada, se asume no aplicado: {ex.Message}"); }

                if (wasApplied)
                {
                    // ShowDiffBlocking.OnApproved YA posteó "✓ Cambios aplicados: ..." — postearlo de
                    // nuevo aquí duplicaba el mensaje en el chat (dos "Cambios aplicados" a 250ms uno del
                    // otro), dando la impresión de que algo se había aprobado solo sin intervención.
                    var okMsg = "Cambios aplicados a " + objName + ".";
                    MarkPlanApplied(objActions, okMsg);
                    // Mismo fix que en la rama CREATE/directOnly de arriba: limpiar _validatedPlans por
                    // objeto tras la aplicación exitosa de este diff, para no dejar bloqueado el objeto
                    // por la condición (c) de IsObjectLockedByActivePlan.
                    InvalidateSupersededPlans(objActions);
                    PostActionSummary(objActions);
                    TryOpenAffectedObjects(objActions);
                    appliedActions.AddRange(objActions);
                }
                else
                {
                    // Rechazado (o falló) — no seguir mostrando el resto del plan encima.
                    if (_phaseOrch != null && _phaseOrch.IsActive)
                    {
                        // El mensaje ya decía "las fases anteriores permanecen" pero llamaba a
                        // RollbackAllPhases (que las borraba) — contradicción real que antes no se notaba
                        // porque el rollback estaba desconectado (bug aparte, ya arreglado) y por eso no
                        // hacía nada. Ahora Abort() (sin revertir la KB) es coherente con lo que el
                        // mensaje siempre dijo.
                        var phNum = _phaseOrch.CurrentPhase?.Number ?? 0;
                        // Capturar ANTES de Abort() (que vacía el estado interno): fix 2026-07-24, este
                        // punto no liberaba NINGÚN agente pospuesto de fases anteriores — quedaban
                        // encolados para siempre tras rechazar el diff.
                        var allPhasesSnapshot = _phaseOrch.AllPhases;
                        _phaseOrch.Abort();
                        ReleaseAgentsForAllPhases(allPhasesSnapshot);
                        DispatchDeferredAgentsFromCoordinator();
                        PostFirst($"Fase {phNum} rechazada. Plan de fases abortado. Las fases anteriores ya aplicadas permanecen (sin reversión automática).");
                    }
                    else
                    {
                        PostFirst(diffResult != null && !diffResult.Success
                            ? "✗ " + objName + ": " + (diffResult.Error ?? "error")
                            : "Cambios rechazados — no se modificó nada.");
                    }
                    break;
                }
            }
            if (appliedActions.Count > 0)
                TryAdvancePhaseAfterApply(appliedActions, "Cambios aplicados.");
            return ApproveJson(true, "Revisá los diffs (antes/después) y apruébalos para aplicar los cambios.");
        }

        // Muestra la ventana de diff en GeneXus (no bloquea). Al APROBAR → ejecuta, marca el plan como
        // aplicado y cachea el resultado del prompt. Al rechazar → no toca nada. prompt puede ser null.
        // Marshalla 'show' al hilo de UI de GeneXus. Abrir ventanas (AddMdiToolWindow) toca la
        // MainWindow, que SOLO puede tocarse desde su hilo; correr inline en el hilo del MCP da
        // "Cross-thread operation not valid". Orden de preferencia:
        //   1) SynchronizationContext de UI (del panel)
        //   2) MainForm.BeginInvoke (respaldo confiable capturado en Initialize, siempre del hilo de UI)
        //   3) inline (último recurso — se loguea como riesgo).
    }
}
