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
        private string ValidateEngineReady()
        {
            if (string.IsNullOrWhiteSpace(_model))
                return Msg.NoModelConfigured(_language);
            if (_llmClient == null)
            {
                // Start() corre en background — esperar signal de que el motor está listo.
                // Timeout generoso para KBs grandes donde el contexto tarda más en construirse.
                if (!_engineReady.Wait(TimeSpan.FromMinutes(2)))
                    return Msg.AiEngineStartTimeout(_language);
            }
            if (_llmClient == null)
                return Msg.AiEngineUnavailableCheckSettings(_language);
            return null;
        }

        public static string ClassifyLlmError(string model, string rawErrorMessage, string language = "es") =>
            ClassifyLlmError(model, new Exception(rawErrorMessage), language);

        // Devuelve true si el nombre del modelo indica que es gratuito.
        private static bool IsModelFree(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return false;
            var ml = model.ToLowerInvariant();
            return ml.Contains("free") || ml.Contains("trial");
        }

        // Clasifica el error del LLM en un mensaje claro para el usuario.
        // Adapta el mensaje según si el modelo es gratuito o de pago.
        // NUNCA devuelve el contexto enviado al LLM, solo el motivo y la guía.
        public static string ClassifyLlmError(string model, Exception ex, string language = "es")
        {
            var rawError = ex?.Message ?? string.Empty;
            var m        = Msg.ModelRef(language, model);
            var e        = rawError.ToLowerInvariant();
            bool isFree  = IsModelFree(model);
            bool Has(params string[] ks) { foreach (var k in ks) if (e.Contains(k)) return true; return false; }

            // ── Timeout ───────────────────────────────────────────────────────────
            var toEx = ex as TimeoutException;
            bool isTimeout = toEx != null || Has("no respondió en", "no respondio en", "timeout",
                                                  "timed out", "no respondió a tiempo",
                                                  "no inició respuesta", "no inicio respuesta",
                                                  "no completó la respuesta");
            if (isTimeout)
            {
                var timeoutMsg = toEx != null && toEx.Data["TimeoutSeconds"] is int secs
                    ? secs + " segundos (tiempo configurado en Ajustes)"
                    : "el tiempo configurado en Ajustes";

                return isFree ? Msg.TimeoutFree(language, m, timeoutMsg) : Msg.TimeoutPaid(language, m, timeoutMsg);
            }

            // ── Sin API key / autenticación ───────────────────────────────────────
            if (Has("401", "403", "unauthorized", "api key", "api_key", "apikey", "invalid_api_key",
                    "authentication", "credential", "missing key", "no api"))
            {
                return isFree ? Msg.AuthFree(language, m) : Msg.AuthPaid(language, m);
            }

            // ── Sin cuota / sin saldo ─────────────────────────────────────────────
            if (Has("429", "quota", "insufficient", "credit", "balance", "billing",
                    "rate limit", "rate_limit", "exceeded", "out of",
                    "saldo", "tokens disponibles", "verificá si tenés"))
            {
                return isFree ? Msg.QuotaFree(language, m) : Msg.QuotaPaid(language, m);
            }

            // ── Error genérico ────────────────────────────────────────────────────
            var detail = rawError.Length > 200 ? rawError.Substring(0, 200) + "…" : rawError;
            return isFree ? Msg.GenericErrorFree(language, m, detail) : Msg.GenericErrorPaid(language, m, detail);
        }

        private static string BuildPanelJson(string explanation, int tokensIn, int tokensOut, decimal costUsd)
        {
            return BuildPanelJson(explanation, null, tokensIn, tokensOut, costUsd);
        }

        // actionsInnerJson: el array de actions serializado (string) que el panel muestra para aprobar.
        // fromCache: el front pinta el badge "CACHÉ" cuando es true.
        // applied: null = no era una respuesta de aplicar (sin 2do badge); true = APLICADO; false = NO APLICADO.
        private static string BuildPanelJson(string explanation, string actionsInnerJson, int tokensIn, int tokensOut, decimal costUsd, bool fromCache = false, bool? applied = null, string phasePlanJson = null, string docsPickerJson = null)
        {
            var cost = costUsd.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var aj  = string.IsNullOrEmpty(actionsInnerJson) ? "null" : "\"" + JsonStr(actionsInnerJson) + "\"";
            var ap  = applied == null ? "null" : (applied.Value ? "true" : "false");
            var ppj = string.IsNullOrEmpty(phasePlanJson) ? "null" : "\"" + JsonStr(phasePlanJson) + "\"";
            var dpj = string.IsNullOrEmpty(docsPickerJson) ? "null" : "\"" + JsonStr(docsPickerJson) + "\"";
            return "{\"explanation\":\"" + JsonStr(explanation) + "\",\"actionsJson\":" + aj +
                   ",\"tokensIn\":" + tokensIn + ",\"tokensOut\":" + tokensOut + ",\"costUsd\":" + cost +
                   ",\"fromCache\":" + (fromCache ? "true" : "false") +
                   ",\"applied\":" + ap +
                   ",\"phasePlanJson\":" + ppj +
                   ",\"docsPickerJson\":" + dpj + "}";
        }

        // ── Pipeline de escritura ─────────────────────────────────────────────

        // Ejecutor de UNA tool de escritura suelta (fallback: el LLM la llamó directo sin pasar por apply_plan).
        // CREATE → ejecuta directo (sin diff). MODIFY/DELETE → acumula en _pendingBatch para mostrar UN solo diff
        // cuando se llame FlushPendingBatch() (antes de la próxima lectura o nuevo prompt).
        private ToolResult ExecuteWriteAction(string name, System.Collections.Generic.Dictionary<string, object> args, SessionContext session)
        {
            try
            {
                var tool   = ToolNameNormalizer.Normalize(name);
                var action = new ToolCallEntry { Tool = tool, Parameters = args ?? new System.Collections.Generic.Dictionary<string, object>() };

                // delete_object/restore_object NUNCA se agrupan/difieren: a diferencia de create/modify,
                // no tiene sentido esperar a que lleguen más tools del mismo objeto (no hay "add_variable
                // después de borrar", ni nada que agregarle a un restore). Antes quedaban "batched" hasta
                // que arrancara el turno SIGUIENTE (FlushPendingBatch corre al inicio del próximo prompt)
                // — el LLM ya le decía al usuario "listo" en el turno actual, sin que nada se hubiera
                // ejecutado todavía. Bug real, reproducido: "Procedure eliminado" en el chat mientras el
                // objeto seguía en la KB. restore_object además NUNCA debe pasar por ValidateAndCorrect
                // (DryRun fuerte): no es código a validar, y DryRunEngine la ejecutaba de verdad contra el
                // objeto temporal, restaurando basura de la papelera por error (bug aparte, ver
                // DryRunEngine.cs) — va directo a ApplyPlanCore sin pasar por acá.
                if (string.Equals(tool, "delete_object", StringComparison.OrdinalIgnoreCase))
                {
                    var single = new System.Collections.Generic.List<ToolCallEntry> { action };
                    var (validated, explanation, _) = ValidateAndCorrect(single, "");
                    if (validated.Count == 0)
                        return ToolResult.Fail("No se pudo validar el borrado: " + explanation);
                    return ApplyPlanCore(validated, false);
                }
                if (string.Equals(tool, "restore_object", StringComparison.OrdinalIgnoreCase))
                {
                    var single = new System.Collections.Generic.List<ToolCallEntry> { action };
                    return ApplyPlanCore(single, false);
                }

                // Acumular SIEMPRE en el batch, incluido create_object. Antes create_object ejecutaba
                // solo e inmediato (sin esperar las tools que le siguen) mientras que add_variable/
                // add_rule/set_part_content del MISMO objeto quedaban en el batch esperando un flush
                // que podía no llegar nunca — el objeto quedaba creado en la KB, pero vacío. Ahora todo
                // el grupo del objeto se acumula junto y se aplica atómicamente en FlushPendingBatch.
                string objKey = (GetParam(action, "objectType") ?? "?") + ":" + (GetParam(action, "objectName") ?? "?");
                _pendingBatch.AddOrUpdate(objKey,
                    k => new System.Collections.Generic.List<ToolCallEntry> { action },
                    (k, list) => { list.Add(action); return list; });

                Log.Info($"[GxBrain] ExecuteWriteAction: '{tool}' para '{objKey}' acumulada (pendientes={_pendingBatch.Sum(kv => kv.Value.Count)}).");
                return ToolResult.Ok(new { batched = true, tool = tool, pendingCount = _pendingBatch.Sum(kv => kv.Value.Count) });
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ExecuteWriteAction '" + name + "'.", ex);
                return ToolResult.Fail(ex.Message);
            }
        }

        // Vacía el batch acumulado: valida todas las acciones juntas, muestra UN solo diff, y al aprobar ejecuta todo.
        private void FlushPendingBatch()
        {
            if (_pendingBatch == null || _pendingBatch.IsEmpty || _dryRun == null || _diffInProgress) return;

            var allActions = _pendingBatch.Values
                .SelectMany(list => list)
                .ToList();

            _pendingBatch.Clear();

            if (allActions.Count == 0) return;

            Log.Info($"[GxBrain] FlushPendingBatch: {allActions.Count} accion(es) agrupadas.");

            try
            {
                // Validar el batch con el MISMO camino que validate_plan/apply_plan: DryRun FUERTE
                // (objeto temporal + Save real) y, si falla, corrección con Sentinel antes de aplicar.
                // Antes esto usaba el DryRun barato (_dryRun.Validate) y, si fallaba, abortaba en
                // silencio sin intentar corregir — una tool suelta llamada directo por el modelo (sin
                // pasar por validate_plan) nunca tenía la chance de Sentinel que sí tiene el flujo de
                // plan. Bug real, reproducido: una rule referenciando un atributo inexistente pasaba el
                // DryRun barato (validador de RulesPart no semántico) y fallaba recién contra el objeto
                // real, sin ningún intento de corrección.
                var (validated, explanation, _) = ValidateAndCorrect(allActions, "");
                if (validated.Count == 0)
                {
                    Log.Warn($"[GxBrain] FlushPendingBatch: el batch no pasó DryRun+Sentinel. {explanation}");
                    return;
                }

                // Un batch puede mezclar objetos nuevos (create_object + sus variables/reglas/código) con
                // objetos existentes que solo se modifican. Cada grupo se aplica según SU propio isCreate:
                // si el grupo trae create_object, va directo (sin diff, atómico con todo lo que lo arma);
                // si no, va por el camino de diff de siempre. Antes se pasaba isCreate=false fijo para
                // TODO el batch — un create_object que llegara acá (tool suelta, sin validate_plan) se
                // intentaba diffear como si el objeto ya existiera.
                // Antes se descartaba el ToolResult de ApplyPlanCore acá — un rechazo/fallo (ej. un
                // delete_object cuyo diff el usuario rechazó, o un DryRun fuerte que falló al aplicar)
                // quedaba silencioso: este log decía "batch ejecutado" igual, sin que nadie —ni el log,
                // ni el chat— se enterara de que en realidad no pasó nada. Bug real, reproducido con un
                // delete_object que la KB seguía mostrando como existente después de "eliminado".
                var groups = GroupActionsByObject(validated);
                var failures = new List<string>();
                foreach (var kv in groups)
                {
                    var objActions   = kv.Value;
                    var groupIsCreate = objActions.Exists(a => string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase));
                    var objName = FirstObjectName(objActions) ?? "?";
                    var r = ApplyPlanCore(objActions, groupIsCreate);
                    bool applied = false;
                    try { applied = r?.Data != null && (bool)(JObject.FromObject(r.Data)["applied"] ?? false); }
                    catch { /* Data sin forma esperada — se asume no aplicado */ }
                    if (!r.Success || !applied)
                    {
                        var reason = !r.Success ? (r.Error ?? "error") : "rechazado/no aplicado";
                        failures.Add($"{objName}: {reason}");
                    }
                }

                if (failures.Count > 0)
                {
                    var msg = "Algunas acciones del batch NO se aplicaron: " + string.Join(" | ", failures);
                    Log.Warn($"[GxBrain] FlushPendingBatch: {msg}");
                    if (_chatTurnActive) PostFirst(msg);
                }
                else
                {
                    Log.Info($"[GxBrain] FlushPendingBatch: batch ejecutado ({validated.Count} accion(es)).");
                }
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] FlushPendingBatch.", ex);
            }
        }

        private static string GetParam(ToolCallEntry action, string key)
        {
            if (action.Parameters == null) return null;
            return action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }

        // ── Flujo del Terminal: validate_plan (antes de mostrar) → apply_plan (diff al aplicar) ─────

        // Descarta cualquier plan pendiente en _validatedPlans que toque los mismos objetos que
        // 'newActions' — son borradores de una edición anterior de la MISMA tarea que el modelo ya
        // abandonó al seguir iterando (llamó validate_plan de nuevo porque no quedó conforme). Sin
        // esto, esos planId viejos seguían siendo aprobables y una aprobación tardía del usuario podía
        // pisar código bueno con una versión peor y ya descartada por el propio modelo.
        private void InvalidateSupersededPlans(System.Collections.Generic.List<ToolCallEntry> newActions)
        {
            var targetObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in newActions)
                if (a?.Parameters != null && a.Parameters.TryGetValue("objectName", out var on) && on != null)
                    targetObjects.Add(on.ToString());
            if (targetObjects.Count == 0) return;

            foreach (var kv in _validatedPlans)
            {
                bool overlaps = kv.Value.Any(a =>
                    a?.Parameters != null && a.Parameters.TryGetValue("objectName", out var on) && on != null
                    && targetObjects.Contains(on.ToString()));
                if (overlaps && _validatedPlans.TryRemove(kv.Key, out _))
                    Log.Info($"[GxBrain] Plan '{kv.Key}' descartado — superado por una versión más nueva de la misma edición ({string.Join(",", targetObjects)}).");
            }
        }

        // validate_plan: corre DryRun + Sentinel sobre el plan y devuelve el plan CORREGIDO + un planId.
        // La IA presenta ESE plan al usuario y, tras la aprobación, llama apply_plan con el planId.
    }
}
