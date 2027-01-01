using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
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
                    "saldo", "tokens disponibles", "verifica si tienes"))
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
        private static string BuildPanelJson(string explanation, string actionsInnerJson, int tokensIn, int tokensOut, decimal costUsd, bool fromCache = false, bool? applied = null, string phasePlanJson = null, string docsPickerJson = null, bool phasePlanAutoConfirmed = false)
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
                   ",\"docsPickerJson\":" + dpj +
                   ",\"phasePlanAutoConfirmed\":" + (phasePlanAutoConfirmed ? "true" : "false") + "}";
        }

        // ── Pipeline de escritura ─────────────────────────────────────────────

        // Ejecutor de UNA tool de escritura suelta (fallback: el LLM la llamó directo sin pasar por apply_plan).
        // CREATE → ejecuta directo (sin diff). MODIFY/DELETE → acumula en _pendingBatch para mostrar UN solo diff
        // cuando se llame FlushPendingBatch() (antes de la próxima lectura o nuevo prompt).
        // Sobrecarga de 3 parámetros (chat/terminal, sin política de agente): es la que se pasa como delegado al
        // servidor MCP compartido (un grupo de métodos con parámetro opcional no es convertible a Func de 3 args).
        private ToolResult ExecuteWriteAction(string name, System.Collections.Generic.Dictionary<string, object> args, SessionContext session)
            => ExecuteWriteAction(name, args, session, null);

        private ToolResult ExecuteWriteAction(string name, System.Collections.Generic.Dictionary<string, object> args, SessionContext session, AgentWriteContext agentCtx)
        {
            try
            {
                var tool   = ToolNameNormalizer.Normalize(name);
                var action = new ToolCallEntry { Tool = tool, Parameters = args ?? new System.Collections.Generic.Dictionary<string, object>() };

                // Solo lectura: una tool suelta de escritura se rechaza en el momento. Antes quedaba "batched=true" y
                // al vaciar el lote la escritura se rechazaba sin que nadie lo viera. table_manage_index con action=list
                // solo lee y sigue su camino.
                bool isIndexList = string.Equals(tool, "table_manage_index", System.StringComparison.OrdinalIgnoreCase)
                    && string.Equals(GetParam(action, "action"), "list", System.StringComparison.OrdinalIgnoreCase);
                var looseRejection = isIndexList ? null : Mcp.Execution.ReadOnlyGate.LooseWriteRejection(IsAgentReadOnly(), _language, tool);
                if (looseRejection != null) return ToolResult.Fail(looseRejection);

                // Política de escritura de agentes (issue #5, AgentWritePolicy = única fuente de verdad).
                // agentCtx != null solo cuando la llamada llega por el servidor MCP DEDICADO de una corrida de
                // agente (o por una acción final de agente): el contexto lleva el objeto que disparó al agente,
                // así que se verifica contra ESE objeto y no contra el que traiga la llamada (antes la guarda
                // buscaba la clave del objeto de la llamada en _activeBackgroundAgentByObject, y una escritura
                // sobre OTRO objeto no coincidía con ninguna clave y pasaba sin filtro). Las llamadas del chat
                // llegan con agentCtx == null y NO se filtran por esta política. El servidor ya evaluó la
                // política; se repite aquí como defensa en profundidad para cualquier otro llamador.
                if (agentCtx != null)
                {
                    var kind = AgentWritePolicy.Classify(_toolsWrapper, tool);
                    var decision = AgentWritePolicy.Evaluate(tool, action.Parameters, agentCtx, kind, AgentCallPath.LiveMcp);
                    if (!decision.Allowed)
                    {
                        Log.Warn($"[GxBrain] Agente '{agentCtx.AgentName}' intentó '{tool}' en vivo — bloqueado: {decision.Reason}");
                        return ToolResult.Fail($"El agente '{agentCtx.AgentName}' no puede usar '{tool}': {decision.Reason}");
                    }
                    // Destino y atribución forzados desde el contexto real (ignora lo que haya puesto el modelo):
                    // la clave del batch ("tipo:nombre") coincide con la que usa FlushPendingBatchForObject.
                    action.Parameters["objectName"] = agentCtx.ObjectName;
                    action.Parameters["objectType"] = agentCtx.ObjectType;
                    if (string.Equals(tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                        action.Parameters["agentName"] = agentCtx.AgentName;
                }

                // table_manage_index con action='list' es de solo LECTURA (no crea ni borra ningún
                // índice) — pero la tool está marcada IsReadOnly=false a nivel de clase porque SÍ
                // puede escribir (create/drop), así que toda invocación, incluido 'list', se
                // clasificaba como escritura y se acumulaba igual en el batch de abajo. Al aplicar,
                // DiffBuilder no genera ningún diff para 'list' (no hay nada que comparar) y
                // ShowDiffBlocking abría una ventana de diff VACÍA — bug real, reproducido en KB
                // de prueba (2026-07-21). Ejecutar 'list' directo, como cualquier
                // lectura, evita todo el pipeline de diff/aprobación para algo que no cambia nada.
                if (string.Equals(tool, "table_manage_index", StringComparison.OrdinalIgnoreCase))
                {
                    var indexAction = GetParam(action, "action");
                    if (string.IsNullOrWhiteSpace(indexAction) || string.Equals(indexAction, "list", StringComparison.OrdinalIgnoreCase))
                        return _toolsWrapper.Invoke(tool, action.Parameters, session);
                }

                // delete_object/restore_object NUNCA se agrupan/difieren: a diferencia de create/modify,
                // no tiene sentido esperar a que lleguen más tools del mismo objeto (no hay "add_variable
                // después de borrar", ni nada que agregarle a un restore). Antes quedaban "batched" hasta
                // que arrancara el turno SIGUIENTE (FlushPendingBatch corre al inicio del próximo prompt)
                // — el LLM ya le decía al usuario "listo" en el turno actual, sin que nada se hubiera
                // ejecutado todavía. Bug real, reproducido: "Procedure eliminado" en el chat mientras el
                // objeto seguía en la KB. restore_object además NUNCA debe pasar por ValidateAndCorrect
                // (DryRun fuerte): no es código a validar, y DryRunEngine la ejecutaba de verdad contra el
                // objeto temporal, restaurando basura de la papelera por error (bug aparte, ver
                // DryRunEngine.cs) — va directo a ApplyPlanCore sin pasar por aquí.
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
                string objKey = (ActionTarget.TypeOf(action) ?? "?") + ":" + (ActionTarget.NameOf(action) ?? "?");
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

        // Guard de reentrancia por EXCLUSIÓN ATÓMICA (D3/C5): 0 = libre, 1 = ocupado. Comparte el
        // MISMO campo entre FlushPendingBatch() y FlushPendingBatchForObject() para que se excluyan
        // mutuamente entre sí y consigo mismos — evita que una tool call en vivo (get_context o un
        // nuevo prompt de chat) dispare un Refine() anidado mientras otra corrección de Sentinel ya
        // está en curso (causa raíz 2 del diagnóstico de esta corrida). PROHIBIDO volatile bool: el
        // check-then-act de un bool no es atómico entre hilos (dos hilos pueden leer 'libre' a la
        // vez y entrar ambos) — Interlocked.CompareExchange resuelve verificación+toma en un solo
        // paso, garantizando que a lo sumo un hilo entra al cuerpo.
        private int _batchFlushInProgress; // 0 = libre, 1 = ocupado

        // Vacía el batch acumulado: valida todas las acciones juntas, muestra UN solo diff, y al aprobar ejecuta todo.
        private void FlushPendingBatch()
        {
            if (_pendingBatch == null || _pendingBatch.IsEmpty || _dryRun == null || _diffInProgress != 0) return;
            if (Interlocked.CompareExchange(ref _batchFlushInProgress, 1, 0) != 0)
            {
                // Ya hay un flush/corrección de Sentinel en curso (de este método o de
                // FlushPendingBatchForObject) — no-op inmediato, nunca anidar un segundo Refine().
                Log.Info("[GxBrain] FlushPendingBatch: ya hay un flush en curso (_batchFlushInProgress) — no-op.");
                return;
            }

            try
            {
                FlushPendingBatchCore();
            }
            finally
            {
                Interlocked.Exchange(ref _batchFlushInProgress, 0);
            }
        }

        private void FlushPendingBatchCore()
        {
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
                // TODO el batch — un create_object que llegara aquí (tool suelta, sin validate_plan) se
                // intentaba diffear como si el objeto ya existiera.
                // Antes se descartaba el ToolResult de ApplyPlanCore aquí — un rechazo/fallo (ej. un
                // delete_object cuyo diff el usuario rechazó, o un DryRun fuerte que falló al aplicar)
                // quedaba silencioso: este log decía "batch ejecutado" igual, sin que nadie —ni el log,
                // ni el chat— se enterara de que en realidad no pasó nada. Bug real, reproducido con un
                // delete_object que la KB seguía mostrando como existente después de "eliminado".
                var groups = DeleteBatch.MergeGroups(GroupActionsByObject(validated));
                var failures = new List<string>();
                foreach (var kv in groups)
                {
                    var objActions   = kv.Value;
                    var groupIsCreate = objActions.Exists(a => string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase));
                    var objName = FirstObjectName(objActions) ?? "?";
                    var r = ApplyPlanCore(objActions, groupIsCreate);
                    bool applied = false;
                    try { applied = r?.Data != null && (bool)(JObject.FromObject(r.Data)["applied"] ?? false); }
                    catch (Exception ex) { Log.Warn($"[GxBrain] Resultado de '{objName}' sin la forma esperada, se asume no aplicado: {ex.Message}"); }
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

        // Descarta (sin aplicar) lo acumulado en el batch para un objeto — usado cuando el agente que lo propuso
        // fue desactivado con /agent off durante su corrida (issue #5).
        private void DiscardPendingBatchForObject(string objType, string objName)
        {
            try
            {
                var objKey = (objType ?? "?") + ":" + (objName ?? "?");
                if (_pendingBatch != null && _pendingBatch.TryRemove(objKey, out var discarded) && discarded != null)
                    Log.Info($"[GxBrain] DiscardPendingBatchForObject('{objKey}'): {discarded.Count} acción(es) descartada(s).");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] DiscardPendingBatchForObject: {ex.Message}"); }
        }

        // Variante de FlushPendingBatch ACOTADA a un solo objeto — usada por RunAgentCore justo
        // después de que el agente termina su Run(): el modelo llama suggest_code_hunks EN VIVO
        // durante su razonamiento (vía MCP, no en el JSON de 'actions'), queda acumulada en
        // _pendingBatch, y sin este flush explícito se quedaba pendiente para siempre (bug real,
        // reproducido 2026-07-22). A diferencia de FlushPendingBatch (que vacía TODO el batch y pasa
        // por ApplyPlanCore/diff), esta va DIRECTO a _execEngine.Execute — un agente nunca debe abrir
        // una ventana de diff (regla del proyecto), y solo se saca del batch la entrada de ESTE
        // objeto puntual, sin tocar lo que el usuario tenga pendiente en su propio chat en paralelo.
        private AgentFlushResult FlushPendingBatchForObject(string objType, string objName)
        {
            var objKey = (objType ?? "?") + ":" + (objName ?? "?");
            if (_pendingBatch == null || !_pendingBatch.TryRemove(objKey, out var actions) || actions == null || actions.Count == 0)
                return AgentFlushResult.Empty();

            // MISMO guard atómico que FlushPendingBatch (D3/C5, _batchFlushInProgress) — si otra
            // corrección de Sentinel ya está en curso (de este método o del general), no se anida un
            // segundo Refine(). Las acciones ya se sacaron del batch arriba (TryRemove) — al ceder
            // el turno se devuelven a _pendingBatch para no perderlas, y el próximo flush (el que
            // libere el guard) las procesa.
            if (Interlocked.CompareExchange(ref _batchFlushInProgress, 1, 0) != 0)
            {
                Log.Info($"[GxBrain] FlushPendingBatchForObject('{objKey}'): ya hay un flush en curso — se reencola sin procesar ahora.");
                _pendingBatch.AddOrUpdate(objKey, actions, (k, existing) => { existing.AddRange(actions); return existing; });
                return AgentFlushResult.AllWith(actions, AgentActionOutcome.Requeued, AgentFlushResult.BusyReason);
            }
            try
            {
                return FlushPendingBatchForObjectCore(objKey, actions);
            }
            finally
            {
                Interlocked.Exchange(ref _batchFlushInProgress, 0);
                SweepResidualTempObjects();
            }
        }

        private AgentFlushResult
            FlushPendingBatchForObjectCore(string objKey, System.Collections.Generic.List<ToolCallEntry> actions)
        {
            Log.Info($"[GxBrain] FlushPendingBatchForObject: {actions.Count} acción(es) para '{objKey}'.");
            try
            {
                // Validar código descomentado de suggest_code_hunks ANTES del DryRun.
                // El DryRun recibe el código YA comentado (// New, // For Each) → el parser de
                // GeneXus no ve comandos reales → no detecta errores. Validamos aquí con el
                // contenido ACTIVO hipotético (descomentado) vía AgentCodeDomainValidator
                // (R2: New en Transaction, R3: For Each en Transaction, R4: eventos inválidos).
                foreach (var a in actions)
                {
                    if (!string.Equals(a?.Tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        var partName = GetAgentActionParam(a, "partName");
                        var actionObjName = GetAgentActionParam(a, "objectName");
                        var actionObjType = GetAgentActionParam(a, "objectType") ?? "";
                        var hunksJson = GetAgentActionParam(a, "hunks");
                        if (string.IsNullOrWhiteSpace(actionObjName) || string.IsNullOrWhiteSpace(hunksJson)) continue;

                        List<CodeHunk> hunks;
                        try { hunks = ParseHunksForValidation(hunksJson); }
                        catch (Exception ex)
                        {
                            Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): no se pudo parsear hunks para validación: {ex.Message}");
                            continue;
                        }
                        if (hunks == null || hunks.Count == 0) continue;

                        var existingActive = ReadCurrentAgentPartContent(partName, actionObjName, actionObjType);
                        var mergedActiveContent = CodeHunkApplier.BuildActivePreview(existingActive, hunks, out _);
                        if (string.IsNullOrWhiteSpace(mergedActiveContent)) continue;

                        var domainViolations = AgentCodeDomainValidator.Validate(mergedActiveContent, actionObjType, partName);
                        if (domainViolations.Count > 0)
                        {
                            var violationMsg = string.Join(" | ", domainViolations);
                            Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): suggest_code_hunks rechazado por AgentCodeDomainValidator. {violationMsg}");
                            return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, violationMsg);
                        }

                        // Pedido explícito del usuario (2026-07-29, bug real reproducido: un agente
                        // propuso la regla 'Warning(...)' — funcion de regla que NO EXISTE en GeneXus
                        // (real: 'error src0295: Unknown rule Warning'). AgentCodeDomainValidator es
                        // solo un heuristico de patrones conocidos (New/For Each mal ubicados, eventos
                        // invalidos) — NUNCA valida si la funcion de regla/comando existe de verdad.
                        // Y el DryRun normal (ValidateAndCorrect, mas abajo) corre sobre el contenido
                        // YA COMENTADO ('// Warning(...)'), que para el parser de GeneXus es texto
                        // inerte — nunca llega a compilar el codigo real, nunca detecta el error.
                        // Mismo mecanismo que ValidateAgentProposedCode ya usa para el camino de
                        // 'resp.Actions' (parser REAL de GeneXus vía validate_part_syntax, en memoria,
                        // sin grabar nada) — aquí faltaba para el camino de suggest_code_hunks EN VIVO.
                        // Regla del usuario: si el agente es 'commented: true', el DryRun DEBE validar
                        // el codigo SIN comentar primero; solo si es valido se comenta e inserta.
                        if (_toolsWrapper != null && !string.IsNullOrWhiteSpace(actionObjName))
                        {
                            var syntaxResult = _toolsWrapper.Invoke("validate_part_syntax", new Dictionary<string, object>
                            {
                                { "objectName", actionObjName },
                                { "objectType", actionObjType },
                                { "partName",   partName },
                                { "code",       mergedActiveContent }
                            }, _session);

                            if (syntaxResult?.Success == true && syntaxResult.Data != null)
                            {
                                var jObj = JObject.Parse(JsonConvert.SerializeObject(syntaxResult.Data));
                                var hasErrors = jObj.Value<bool?>("hasErrors") ?? false;
                                var isValid = jObj.Value<bool?>("isValid") ?? true;
                                if (hasErrors || !isValid)
                                {
                                    var errorTexts = (jObj["errors"] as JArray)?
                                        .Select(e => e.Value<string>("text")).Where(t => !string.IsNullOrWhiteSpace(t)).ToList()
                                        ?? new List<string>();
                                    var detail = errorTexts.Count > 0 ? string.Join("; ", errorTexts) : (jObj.Value<string>("errorText") ?? "sintaxis inválida");
                                    Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): suggest_code_hunks rechazado por el parser real de GeneXus. {detail}");
                                    return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, detail);
                                }
                            }
                            else if (syntaxResult?.Success == false)
                            {
                                Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): validate_part_syntax no pudo correr: {syntaxResult?.Error}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): error validando suggest_code_hunks: {ex.Message}");
                    }
                }

                var (validated, explanation, _) = ValidateAndCorrect(actions, "");
                if (validated == null || validated.Count == 0)
                {
                    Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): no pasó DryRun+Sentinel. {explanation}");
                    return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed,
                        string.IsNullOrWhiteSpace(explanation) ? "no pasó la validación (DryRun/Sentinel)" : explanation);
                }
                if (_execEngine == null)
                    return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, "ExecutionEngine no disponible");

                var exec = ExecuteAgentPlan(validated);
                if (!exec.Success && IsAgentReadOnly())
                {
                    // Solo lectura activado mientras se validaba: la propuesta queda como plan pendiente.
                    var parts = objKey.Split(new[] { ':' }, 2);
                    var planId = StoreAgentProposal("agente", parts[0], parts[parts.Length - 1], validated);
                    return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, Msg.ReadOnlyKeepsPlan(_language, planId));
                }
                if (!exec.Success)
                {
                    Log.Warn($"[GxBrain] FlushPendingBatchForObject('{objKey}'): ejecución falló: {exec.Error}");
                    return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, exec.Error ?? "error desconocido al ejecutar");
                }

                // Resultado POR ACCIÓN (issue #10): lo ejecutado se clasifica en aplicada / no-op
                // (duplicada, suggest_code_hunks con hunksApplied=0); lo que el original traía y no
                // sobrevivió a la validación queda como descartada. Así el llamador sigue con el resto
                // de las acciones en lugar de salir antes.
                var result = AgentFlushResult.FromExecution(actions, validated, exec);
                if (!result.Applied)
                    Log.Info($"[GxBrain] FlushPendingBatchForObject('{objKey}'): ejecutó sin error pero no aplicó nada nuevo (duplicado).");
                return result;
            }
            catch (Exception ex)
            {
                Log.Error($"[GxBrain] FlushPendingBatchForObject('{objKey}').", ex);
                return AgentFlushResult.AllWith(actions, AgentActionOutcome.Failed, ex.Message);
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
                if (ActionTarget.NameOf(a) is string target)
                    targetObjects.Add(target);
            if (targetObjects.Count == 0) return;

            foreach (var kv in _validatedPlans)
            {
                bool overlaps = kv.Value.Any(a =>
                    ActionTarget.NameOf(a) is string on && targetObjects.Contains(on));
                if (overlaps && _validatedPlans.TryRemove(kv.Key, out _))
                    Log.Info($"[GxBrain] Plan '{kv.Key}' descartado — superado por una versión más nueva de la misma edición ({string.Join(",", targetObjects)}).");
            }
        }

        // validate_plan: corre DryRun + Sentinel sobre el plan y devuelve el plan CORREGIDO + un planId.
        // La IA presenta ESE plan al usuario y, tras la aprobación, llama apply_plan con el planId.
    }
}
