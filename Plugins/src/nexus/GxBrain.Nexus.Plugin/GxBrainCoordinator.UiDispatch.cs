using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Nexus.Tools.Tools.Base;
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
        private void DispatchToUi(SynchronizationContext ui, Action show)
        {
            // 1) Contexto de UI (del panel actual o el global capturado en el hilo de GeneXus).
            //    Post entrega la orden al hilo principal, que es quien abre el diff.
            var ctx = ui ?? GxBrainPackage.UiSyncContext;
            if (ctx != null) { ctx.Post(_ => show(), null); return; }

            // 2) Respaldo: un Control VIVO del hilo de UI, buscado AL MOMENTO (no en Initialize,
            //    que puede correr antes de que exista la ventana). BeginInvoke marshalla al hilo
            //    en que se creó ese control = el hilo principal de GeneXus.
            var form = FindLiveUiForm();
            if (form != null)
            {
                try { form.BeginInvoke(show); return; }
                catch (Exception ex) { Log.Error("[GxBrain] DispatchToUi: BeginInvoke al hilo de UI falló; se intenta inline.", ex); }
            }

            // 3) Último recurso: inline. Se loguea como riesgo (puede dar cross-thread).
            Log.Warn($"[GxBrain] DispatchToUi: sin contexto de UI ni form vivo — corriendo inline en thread={Thread.CurrentThread.ManagedThreadId} (riesgo cross-thread).");
            show();
        }

        // Busca un Form vivo (no dispuesto, con handle creado) del hilo de UI de GeneXus.
        // Se consulta OpenForms en el momento del dispatch: para entonces el IDE ya está completo
        // y la ventana principal existe, aunque en Initialize OpenForms estuviera vacía.
        private System.Windows.Forms.Form FindLiveUiForm()
        {
            try
            {
                var captured = GxBrainPackage.UiMainForm;
                if (captured != null && !captured.IsDisposed && captured.IsHandleCreated)
                    return captured;

                foreach (System.Windows.Forms.Form f in System.Windows.Forms.Application.OpenForms)
                {
                    if (f != null && !f.IsDisposed && f.IsHandleCreated)
                        return f;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] FindLiveUiForm: error buscando ventana de UI: " + ex.Message);
            }
            return null;
        }

        // Valida (DryRun) y, si falla, corrige con Sentinel — ANTES de mostrar el plan al usuario.
        // El 3er elemento (cyclesUsed) es null cuando Sentinel no intervino (DryRun pasó directo).
        private (System.Collections.Generic.List<ToolCallEntry>, string, int?) ValidateAndCorrect(
            System.Collections.Generic.List<ToolCallEntry> actions, string explanation,
            System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken),
            bool allowInternalCorrection = true,
            string perfOp = "validate")
        {
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _lastValidateAndCorrectDryRun = null;
            // Sin sesión no se valida (el DryRun crea temporales en la KB) y el plan queda vacío: nada se aplica.
            if (!IsSessionAllowed())
            {
                Log.Warn("[Login] Validación de plan bloqueada: no hay sesión de GitHub.");
                return (new System.Collections.Generic.List<ToolCallEntry>(), LoginRequiredChatMessage(), null);
            }
            if (_dryRun == null) return (actions, explanation, null);

            // Pre-validación en frío: corta errores obvios (PK auto-generada, falta dataType,
            // objeto ya existe, atributo duplicado, referencias a símbolos inexistentes en código)
            // sin tocar la KB real — evita el ciclo caro DryRun → Sentinel → LLM.
            if (_toolsWrapper != null)
            {
                var preCheck = PlanPreValidator.Validate(actions, _toolsWrapper, _session);
                LogPerf(perfOp, "pre-validation", sw);
                Log.Info($"[GxBrain/Perf] ValidateAndCorrect: PlanPreValidator → {sw.ElapsedMilliseconds}ms (blocking={preCheck.HasBlockingErrors}, stripped={preCheck.ActionsToStrip.Count})");

                // Descarte silencioso de acciones con patrón 100% determinístico (ej. PK
                // auto-generada) — pedido explícito del usuario (2026-07-29): en vez de rechazar
                // todo el plan y esperar que el LLM "aprenda" a corregir algo que nunca tiene una
                // variante válida, se saca esa acción puntual y el resto del plan sigue su curso
                // normal (DryRun real). Orden descendente: sacar de atrás para adelante para que
                // los índices de las acciones que quedan por sacar no se corran.
                if (preCheck.ActionsToStrip.Count > 0)
                {
                    foreach (var stripIdx in preCheck.ActionsToStrip.Distinct().OrderByDescending(i => i))
                    {
                        if (stripIdx < 0 || stripIdx >= actions.Count) continue;
                        var stripped = actions[stripIdx];
                        var reason = preCheck.Errors.FirstOrDefault(e => e.ActionIndex == stripIdx)?.Issue;
                        Log.Info($"[GxBrain] PlanPreValidator: acción {stripIdx + 1} ({stripped?.Tool}) descartada automáticamente del plan. {reason}");
                        actions.RemoveAt(stripIdx);
                    }
                    // Si el plan solo contenía esa acción (ej. un intento de agregar/quitar SOLO la
                    // PK auto-generada), no queda nada que validar — cortar aquí en vez de mandar un
                    // DryRun vacío a la KB real.
                    if (actions.Count == 0)
                    {
                        Log.Info("[GxBrain] ValidateAndCorrect: el plan quedó vacío tras descartar acciones automáticas — nada que aplicar.");
                        return (new System.Collections.Generic.List<ToolCallEntry>(),
                                explanation + "\n\nEl plan no tenía ninguna acción real una vez descartada la clave primaria automática — no hay nada que aplicar.",
                                null);
                    }
                }

                if (preCheck.HasBlockingErrors)
                {
                    var detail = string.Join(" | ", preCheck.Errors.Where(e => e.IsBlocking).Take(3).Select(e => $"[{e.ToolName}] {e.Issue}"));
                    Log.Warn($"[GxBrain] PlanPreValidator: {preCheck.Errors.Count(e => e.IsBlocking)} error(es) bloqueante(s) antes del DryRun. {detail}");
                    return (new System.Collections.Generic.List<ToolCallEntry>(),
                            explanation + "\n\n⚠️ Errores detectados antes de validar contra GeneXus:\n" + preCheck.FormatForLlm(),
                            null);
                }
            }

            // Solo lectura: sin DryRun ni Sentinel (ambos escriben temporales en la KB). Igual que ValidateReadOnlyPlan,
            // basta el prevalidador. El chat muestra la tarjeta del plan y, al aprobarla, entrega la guía.
            if (IsAgentReadOnly())
            {
                _lastValidateAndCorrectDryRun = null;
                Log.Info("[GxBrain] ValidateAndCorrect con solo lectura: sin DryRun ni Sentinel; solo prevalidador.");
                return (actions, explanation, null);
            }

            sw.Restart();
            DryRunResult dry;
            try
            {
                dry = _dryRun.ValidateStrong(_session, actions, cancellationToken: cancellationToken);   // crea objeto temporal y valida el plan completo
            }
            catch (GxBrain.Nexus.Tools.Tools.Validation.Rollback.ValidationBlockedException ex)
            {
                // No es un error del plan: no se corrige, se avisa al usuario.
                Log.Warn("[GxBrain] ValidateAndCorrect: " + ex.Message);
                return (new System.Collections.Generic.List<ToolCallEntry>(), explanation + "\n\n⚠️ " + ex.Message, null);
            }
            LogPerf(perfOp, "dryrun", sw);
            Log.Info($"[GxBrain/Perf] ValidateAndCorrect: DryRun.ValidateStrong → {sw.ElapsedMilliseconds}ms (executable={dry.Executable}, errores={dry.Errores?.Count ?? 0})");
            if (dry.Executable) { _lastValidateAndCorrectDryRun = dry; Log.Info($"[GxBrain/Perf] ValidateAndCorrect: TOTAL={swTotal.ElapsedMilliseconds}ms (DryRun pasó directo)"); return (actions, explanation, null); }

            // Corrector interno (Sentinel → LLM por opencode) SOLO cuando lo conduce el chat o un agente
            // (ver CorrectionPolicy). Con un cliente MCP externo (Claude Code, opencode u otro por terminal)
            // no se invoca: se devuelven los errores del DryRun para que ese agente corrija el plan. En GX16
            // _sentinel es null (no se arma el motor opencode), así que este bloque tampoco corre.
            if (_sentinel != null && allowInternalCorrection)
            {
                var objectType = FirstObjectType(actions);
                var agentModel = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel;
                // 'dry' de arriba ya es el resultado de validar estas MISMAS actions — pasarlo evita que
                // el ciclo 1 de Refine repita la validación completa (crear temporal + clonar todo el
                // objeto real) para llegar exactamente al mismo resultado que ya tenemos aquí.
                string kbLimitsHint = null;
                try { kbLimitsHint = KbToolBase.BuildKbLimitsContextBlock(); }
                catch (Exception ex) { Log.Warn("[GxBrain] BuildKbLimitsContextBlock falló en ValidateAndCorrect: " + ex.Message); }
                sw.Restart();
                var refined = _sentinel.Refine(_session, BuildActionsResponse(explanation, actions), objectType, agentModel,
                    onProgress: text => PostSentinelProgress(text), knownFailedDryRun: dry, kbLimitsHint: kbLimitsHint,
                    cancellationToken: cancellationToken);
                LogPerf(perfOp, "sentinel", sw);
                Log.Info($"[GxBrain/Perf] ValidateAndCorrect: Sentinel.Refine → {sw.ElapsedMilliseconds}ms (valid={refined.IsValid}, cycles={refined.CyclesUsed})");
                if (refined.IsValid)
                {
                    _lastValidateAndCorrectDryRun = refined.FinalDryRun;
                    var corrected = ExtractActionsFromResponse(refined.CorrectedResponse);
                    var corrExpl  = ExtractExplanation(refined.CorrectedResponse);
                    return (corrected.Count > 0 ? corrected : actions,
                            string.IsNullOrEmpty(corrExpl) ? explanation : corrExpl,
                            refined.CyclesUsed);
                }
            }
            // No se pudo corregir (o no corresponde corregir internamente) → se devuelven los errores del
            // DryRun. Con cliente externo esto es lo esperado: corrige el agente que conduce (Claude, etc.).
            if (!allowInternalCorrection)
                Log.Info("[GxBrain] ValidateAndCorrect: corrección interna omitida (conduce un cliente externo); se devuelven los errores del DryRun.");
            Log.Info($"[GxBrain/Perf] ValidateAndCorrect: TOTAL={swTotal.ElapsedMilliseconds}ms (rechazado)");
            return (new System.Collections.Generic.List<ToolCallEntry>(),
                    explanation + "\n\n⚠️ El plan no pasó la validación de GeneXus: " + string.Join(" | ", dry.Errores),
                    null);
        }

        private static System.Collections.Generic.List<ToolCallEntry> ParseActions(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new System.Collections.Generic.List<ToolCallEntry>();
            if (json.TrimStart().StartsWith("["))
                return JsonConvert.DeserializeObject<System.Collections.Generic.List<ToolCallEntry>>(json)
                    ?? new System.Collections.Generic.List<ToolCallEntry>();
            return ExtractActionsFromResponse(json);
        }

        private static System.Collections.Generic.List<ToolCallEntry> ExtractActionsFromResponse(string json)
        {
            try
            {
                var parsed = JsonConvert.DeserializeObject<LlmResponse>(json);
                if (parsed?.Actions != null) return parsed.Actions;
            }
            catch (Exception ex) { Log.Warn($"[ExtractActionsFromResponse] No era LlmResponse: {ex.Message}."); }
            return new System.Collections.Generic.List<ToolCallEntry>();
        }

        private static string BuildActionsResponse(string explanation, System.Collections.Generic.List<ToolCallEntry> actions)
        {
            return JsonConvert.SerializeObject(new { explanation = explanation ?? "", actions }, Formatting.None);
        }

        private static string ExtractExplanation(string json)
        {
            try { var jo = JObject.Parse(json); return (string)jo["explanation"]; }
            catch (Exception ex) { Log.Warn($"[ExtractExplanation] JSON inválido: {ex.Message}."); return null; }
        }

        private static string FirstObjectType(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            foreach (var a in actions)
                if (a?.Parameters != null && a.Parameters.TryGetValue("objectType", out var v) && v != null)
                    return v.ToString();
            return null;
        }

        private static string FirstObjectName(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            foreach (var a in actions)
                if (ActionTarget.NameOf(a) is string name)
                    return name;
            return null;
        }

        // delete_object/restore_object no tienen "antes/después" que comparar — mostrar el diff
        // (pensado para MODIFY) es ruido y, peor, una ventana de diff aparte que el usuario nunca ve
        // mientras interactúa por chat (bug real: el borrado quedaba pendiente de una ventana MDI
        // invisible para el flujo del chat, y FlushPendingBatch lo daba por aplicado igual). Un grupo
        // 100% de estas dos tools se trata como CREATE: ejecuta directo, sin diff — la confirmación ya
        // la dio el usuario/LLM (parámetro 'confirm' de delete_object, o el propio pedido de restaurar).
        private static readonly System.Collections.Generic.HashSet<string> DirectExecuteTools =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { "delete_object", "restore_object" };

        private static bool IsDirectExecuteOnly(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return false;
            if (actions.TrueForAll(a => DirectExecuteTools.Contains(a?.Tool ?? ""))) return true;

            // restore_object + otras acciones sobre el MISMO objeto (ej. set_part_content para
            // reemplazar el código restaurado) — "restaurar y aplicar el cambio en un solo paso, sin
            // diff intermedio" (decisión explícita: no hay un "antes" real que mostrar, el objeto
            // todavía no existe hasta que restore_object corre).
            return actions.Exists(a => string.Equals(a?.Tool, "restore_object", StringComparison.OrdinalIgnoreCase));
        }

        private static System.Collections.Generic.Dictionary<(string objType, string objName), System.Collections.Generic.List<ToolCallEntry>> GroupActionsByObject(
            System.Collections.Generic.List<ToolCallEntry> actions)
        {
            // Tipo/nombre canónico por objeto (primer valor no vacío visto, comparación case-insensitive).
            // Sin esto, dos acciones para el MISMO objeto con objectType inconsistente (ej. "Procedure" en
            // una, vacío en otra — pasa cuando el modelo omite el campo en alguna acción del plan) se
            // agrupaban como dos objetos distintos → dos ventanas de diff seguidas, la segunda cerraba a
            // la primera antes de que el usuario pudiera verla completa ("el diff está vacío").
            var canonicalName = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var canonicalType = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                var name = ActionTarget.NameOf(a) ?? "";
                var type = ActionTarget.TypeOf(a) ?? "";
                if (name.Length == 0) continue;
                if (!canonicalName.ContainsKey(name)) canonicalName[name] = name;
                if (!canonicalType.TryGetValue(name, out var existing) || string.IsNullOrEmpty(existing))
                    canonicalType[name] = type;
            }

            var groups = new System.Collections.Generic.Dictionary<(string, string), System.Collections.Generic.List<ToolCallEntry>>();
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                var name = ActionTarget.NameOf(a) ?? "";
                var canonName = canonicalName.TryGetValue(name, out var cn) ? cn : name;
                var canonType = canonicalType.TryGetValue(name, out var ct) ? ct : "";
                // Reescribir el objectType de CADA acción con el canónico — sin esto, una acción que
                // trajo el tipo vacío (el modelo lo omite seguido; es Optional en las tools) quedaba con
                // "" mientras otra del MISMO objeto sí lo traía, y ese desalineamiento se propagaba a
                // DiffBuilder (diffs con objectType distinto → filtro roto → "diff vacío").
                if (!string.IsNullOrEmpty(canonType)) a.Parameters["objectType"] = canonType;
                var key = (canonType, canonName);
                if (!groups.ContainsKey(key)) groups[key] = new System.Collections.Generic.List<ToolCallEntry>();
                groups[key].Add(a);
            }
            return groups;
        }

        // Verifica contra la KB real si alguno de los objetos de la fase ya existe — usado para no
        // confiar ciegamente en que "el modelo respondió sin acciones" significa "ya está aplicado".
        // Sin objectNames para comparar (fase sin objeto explícito), no hay forma de contradecir al
        // modelo — se devuelve true para mantener el comportamiento previo en ese caso.
    }
}
