using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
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
            ClearPendingPlan();   // el usuario decidió — deja de estar pendiente, se haya podido aplicar o no
            EnsureSettings();
            if (_readonly)
                return ApproveJson(false, "Modo solo lectura activado. Desactivalo en Configuración para aplicar cambios.");
            System.Collections.Generic.List<ToolCallEntry> actions;
            try { actions = ParseActions(actionsJson); }
            catch (Exception ex) { return ApproveJson(false, "Acciones inválidas: " + ex.Message); }

            Log.Info("[GxBrain/Approve] HandleApprove: " + actions?.Count + " acción(es) parseadas: " +
                     string.Join(", ", (actions ?? new System.Collections.Generic.List<ToolCallEntry>()).Select(a => a?.Tool ?? "?")));

            if (actions == null || actions.Count == 0)
                return ApproveJson(true, "Sin acciones para aplicar.");
            if (_execEngine == null)
                return ApproveJson(false, "Pipeline de escritura no inicializado.");

            // Defensa: si llegaron lecturas, ejecutarlas directo y dejar solo escrituras (sin diff por lecturas).
            actions = ExecuteReadsKeepWrites(actions);
            Log.Info("[GxBrain/Approve] Tras ExecuteReadsKeepWrites: " + actions.Count + " acción(es): " +
                     string.Join(", ", actions.Select(a => a?.Tool ?? "?")));
            if (actions.Count == 0)
                return ApproveJson(true, "Listo (no había cambios para aplicar).");

            // Guard: un plan ya aplicado no se reaplica (mismo criterio que el chat, por contenido del plan).
            if (PlanAlreadyApplied(actions, out var prevApplied))
                return ApproveJson(true, "Esto ya se aplicó antes, no se volvió a tocar la KB. " + (prevApplied ?? ""));

            // Ver comentario igual en ApplyPlanForTerminal/ApplyPlanCore: el DryRun previo valida contra
            // un objeto temporal, no contra el real — sin este chequeo, un plan que toca un objeto
            // inexistente sin crearlo terminaba mostrando un diff "antes vacío" y fallando al aplicar.
            if (PhaseActionsMissingCreate(actions))
            {
                Log.Warn("[GxBrain/Approve] PhaseActionsMissingCreate devolvió true — rechazado.");
                return ApproveJson(false, "El plan incluye acciones sobre un objeto que no existe en la KB y este mismo plan no lo crea (falta 'create_object'). No se aplicó nada.");
            }

            // CREATE (el plan crea el objeto) → sin diff, ejecuta directo.
            // DELETE puro → mismo trato: no hay "antes/después" que comparar, la confirmación ya
            // pasó por acá (el usuario aprobó este plan) o por el parámetro 'confirm' de delete_object.
            bool isCreate = actions.Exists(a => string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase));
            bool directOnly = IsDirectExecuteOnly(actions);
            Log.Info($"[GxBrain/Approve] isCreate={isCreate} directOnly={directOnly} → " +
                     (isCreate || directOnly ? "ejecución directa" : "camino de diff"));
            if (isCreate || directOnly)
            {
                var exec = _execEngine.Execute(_session, actions);
                if (!exec.Success)
                    return ApproveJson(false, (exec.Error ?? "error") + (exec.RolledBack ? " — se revirtió todo." : ""));
                var okMsg = isCreate
                    ? "Creado: " + string.Join(", ", exec.ExecutedTools)
                    : "Eliminado: " + string.Join(", ", exec.ExecutedTools);
                MarkPlanApplied(actions, okMsg);
                TryOpenAffectedObjects(actions);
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
            var groups = GroupActionsByObject(actions);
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
                catch { /* Data sin forma esperada — se asume no aplicado */ }

                if (wasApplied)
                {
                    // ShowDiffBlocking.OnApproved YA posteó "✓ Cambios aplicados: ..." — postearlo de
                    // nuevo acá duplicaba el mensaje en el chat (dos "Cambios aplicados" a 250ms uno del
                    // otro), dando la impresión de que algo se había aprobado solo sin intervención.
                    var okMsg = "Cambios aplicados a " + objName + ".";
                    MarkPlanApplied(objActions, okMsg);
                    PostActionSummary(objActions);
                    TryOpenAffectedObjects(objActions);
                    TryAdvancePhaseAfterApply(objActions, okMsg);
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
                        _phaseOrch.Abort();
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
            return ApproveJson(true, "Revisá los diffs (antes/después) y aprobalos para aplicar los cambios.");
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
