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
        private string ProcessPrompt(string prompt, string sessionIdOverride = null)
        {
            // Los planIds sólo son válidos dentro del turno en que se generaron.
            // Al empezar un nuevo prompt del usuario, cualquier planId anterior expira.
            _validatedPlans.Clear();
            _pendingChatPhasePlan = null;
            // El usuario abandonó el plan pendiente (si había uno) sin aprobarlo ni rechazarlo
            // explícitamente — mismo criterio que "Rechazar": si esa validación había comprometido una
            // dependencia real contra la KB (ver DryRunEngine), revertirla antes de seguir. No interfiere
            // con la cadena de fases de /autoaccept: eso corre por ExecuteNextPhase, no vuelve a pasar
            // por acá en cada fase.
            RollbackPendingRealDependencyCommits();

            FlushPendingBatch();
            if (!_contextReady)
                return BuildPanelJson(Msg.ContextGeneratingRaw(_language), 0, 0, 0m);

            Log.Info("[GxBrain] Prompt recibido: " + prompt);
            prompt = (prompt ?? "").Trim();

            // /nocache (en cualquier parte del mensaje): fuerza respuesta sin LEER el caché y lo refresca.
            bool bypassCache = false;
            if (!string.IsNullOrEmpty(prompt) &&
                prompt.IndexOf("/nocache", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bypassCache = true;
                prompt = System.Text.RegularExpressions.Regex.Replace(
                    prompt, @"\s*/nocache\s*", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                Log.Info("[GxBrain] /nocache → se omite la lectura del caché.");
            }

            // /autoaccept (en cualquier parte del mensaje): auto-aprueba, sin pedir click, todo lo que
            // resulte de ESTA tarea (plan(es) del chat + fases sucesivas + ventana de diff sobre objetos
            // existentes). Ver _autoAcceptActive: se apaga solo cuando la tarea termina (última fase
            // aplicada, o el único plan si no hay fases).
            if (!string.IsNullOrEmpty(prompt) &&
                prompt.IndexOf("/autoaccept", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _autoAcceptActive = true;
                prompt = System.Text.RegularExpressions.Regex.Replace(
                    prompt, @"\s*/autoaccept\s*", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                Log.Info("[GxBrain] /autoaccept → se auto-aprueban planes y diffs de esta tarea sin pedir confirmación.");
            }

            // /refresh (en cualquier parte del mensaje): re-lee la KB y actualiza el contexto YA
            // (el refresh automático corre cada KnowledgeTtlHours). Necesario cuando se crean o
            // borran objetos por fuera del chat: sin esto, el modelo sigue "viendo" objetos que
            // ya no existen hasta el próximo ciclo del timer.
            if (!string.IsNullOrEmpty(prompt) &&
                prompt.IndexOf("/refresh", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                prompt = System.Text.RegularExpressions.Regex.Replace(
                    prompt, @"\s*/refresh\s*", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                bypassCache = true;   // el caché de respuestas quedó viejo junto con el contexto
                string refreshMsg;
                try
                {
                    var diff = _ctxSvc?.Refresh(_language);
                    refreshMsg = diff != null && diff.HasChanges
                        ? Msg.ContextUpdatedWithChanges(_language, diff.Added.Count, diff.Removed.Count, diff.Modified.Count)
                        : Msg.ContextUpdatedNoChanges(_language);
                    Log.Info("[GxBrain] /refresh → " + refreshMsg);
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] /refresh falló.", ex);
                    refreshMsg = Msg.ContextUpdateFailed(_language, ex.Message);
                }

                // /refresh solo (sin más texto): responder la confirmación sin pasar por el LLM.
                if (string.IsNullOrEmpty(prompt))
                    return BuildPanelJson(refreshMsg, 0, 0, 0m);
            }

            // /docs [funcional|tecnico|ambos] o pedido explícito de documentación: en vez de
            // arrancar directo, se muestra una tarjeta para elegir qué secciones incluir (todas
            // tildadas por defecto) — así el usuario puede saltear lo que no necesita y el
            // reporte sale más rápido y más enfocado. El pipeline por secciones en sí (fases
            // duras — N pedidos chicos al LLM en vez de uno gigante que revienta el timeout en
            // KBs grandes) arranca recién al confirmar la tarjeta (case "confirmDocsSections").
            var docsView = DetectDocsRequest(prompt);
            if (docsView != null)
            {
                // Bug real 2026-07-16: este camino devolvía la tarjeta de secciones SIN pasar por
                // SaveHistory — como casi toda la actividad de una KB puede ser generar reportes,
                // la conversación entera quedaba sin guardar en BD (GetRecentHistory devolvía 0
                // entradas siempre, aunque la sesión persistiera bien) y el chat parecía "vacío"
                // al reabrir GeneXus, sin serlo — nunca hubo nada guardado para restaurar.
                var docsMsg = Msg.DocsPickSections(_language, docsView);
                SaveHistory(prompt, docsMsg);
                return BuildPanelJson(docsMsg, null, 0, 0, 0m, docsPickerJson: BuildDocsPickerJson(docsView));
            }

            // Respuestas cortas (≤ 15 chars) nunca se cachean: son confirmaciones/rechazos dependientes
            // del contexto actual ("si", "no", "ok", "dale", "hazlo", etc.). Su hash colisionaría con
            // respuestas a otros planes.
            if (!bypassCache && !string.IsNullOrEmpty(prompt) && prompt.Trim().Length <= 15)
            {
                bypassCache = true;
                Log.Info("[GxBrain] Prompt corto ≤15 chars → bypass cache.");
            }

            // Llamadas de fase (ExecuteNextPhase pasa sessionIdOverride) NUNCA usan caché — ni leen ni
            // guardan. La clave del caché es KB+ambiente+sesión de CHAT+modelo+texto; no conoce la sesión
            // de opencode de la fase ni su RunId, así que una fase que falló (sin acciones) quedaba
            // guardada y se repetía en cualquier corrida futura con el mismo texto de fase, aunque fuera
            // una sesión nueva. Bug real, reproducido: "Cache HIT" en un reintento con sesión nueva.
            if (!bypassCache && sessionIdOverride != null)
            {
                bypassCache = true;
                Log.Info("[GxBrain] Llamada de fase → bypass cache (nunca se cachea).");
            }

            // Paso 0: validación de entrada (leyes de seguridad, se aplica en código).
            if (GxBrainLaws.Nivel0.ContainsViolation(prompt))
            {
                Log.Warn("[GxBrain] Prompt rechazado por GxBrainLaws (Paso 0).");
                return BuildPanelJson(Msg.GenericDenialResponse(_language), 0, 0, 0m);
            }

            EnsureSettings();   // _tone / _model desde las preferencias persistidas

            // Plan pendiente sin resolver: no se genera un plan nuevo por encima de uno que el usuario
            // todavía no aprobó ni canceló. Sin esto, un segundo pedido podía crear una tarjeta de plan
            // separada mientras la primera quedaba huérfana en el chat, sin relación entre ambas.
            var currentPending = GetPendingPlan();
            if (currentPending != null)
            {
                var pendMsg = Msg.PendingPlanExists(_language, currentPending.Summary);
                SaveHistory(prompt, pendMsg);
                return BuildPanelJson(pendMsg, null, 0, 0, 0m);
            }

            // Caché de respuestas: clave por KB + environment + sesión + modelo + mensaje. Va ANTES de la
            // detección de fases a propósito — un pedido repetido igual a uno ya resuelto no debe volver
            // a llamar al LLM para redescomponerlo en fases (bug detectado: la detección de fases estaba
            // antes del caché y por eso repetir el mismo pedido nunca pegaba en caché).
            var cleanPrompt = string.IsNullOrEmpty(prompt) ? "" : System.Text.RegularExpressions.Regex.Replace(prompt.Trim(), @"[⧉✓✗•]+", "").Trim();
            var cacheKey = _cache != null
                ? CacheRepository.ComputeHash((_session.KbPath ?? "") + "|" + (_session.EnvironmentPath ?? "") + "|" + (_session.SessionId ?? "") + "|" + (_model ?? "") + "|" + (cleanPrompt ?? ""))
                : null;
            if (!bypassCache && _cache != null && cacheKey != null)
            {
                try
                {
                    if (_cache.TryGet(cacheKey, out var cached) && !string.IsNullOrEmpty(cached))
                    {
                        Log.Info("[GxBrain] Cache HIT.");
                        // Mostrar SIEMPRE texto limpio (nunca JSON crudo). UnpackCache conserva el markdown
                        // y el código tal cual se mostró antes, y recupera el estado aplicado para el badge.
                        var (cleanCached, appliedSt) = UnpackCache(cached);
                        SaveHistory(prompt, cleanCached);
                        // Cacheado = ya se respondió/aplicó antes; no se reejecuta nada, solo se muestra.
                        return BuildPanelJson(cleanCached, null, 0, 0, 0m, fromCache: true, applied: appliedSt);
                    }
                }
                catch (Exception ex) { Log.Warn("[GxBrain] Cache TryGet: " + ex.Message); }
            }

            // Detección multifase: si el pedido involucra múltiples objetos o es muy extenso,
            // descomponer primero y presentar el plan de fases al usuario para aprobación.
            if ((_phaseOrch == null || !_phaseOrch.IsActive) && !bypassCache && _llmClient != null)
            {
                // Inventario real de la KB: sin esto, el criterio "2+ objetos mencionados" nunca
                // dispara porque el set queda vacío (bug detectado — no se estaba poblando).
                var knownNames = new HashSet<string>(
                    _ctxSvc?.GetKnownObjectNames() ?? System.Array.Empty<string>(),
                    StringComparer.OrdinalIgnoreCase);

                // Un follow-up corto ("procesalo", "dale", "hazlo") no menciona objetos por sí solo,
                // pero puede referirse al pedido anterior. Solo en ESE caso sumamos el turno de usuario
                // anterior al texto de detección (nunca se toca el prompt real que ve el LLM). Si el
                // prompt actual YA nombra algún objeto propio, se analiza solo — evita que un pedido
                // puntual sobre 1 objeto herede de arrastre los 10 objetos de un pedido anterior ya
                // resuelto y dispare fases sobre trabajo que no corresponde.
                var promptMentionsOwnObject = knownNames.Any(n => prompt.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);
                var detectionText = prompt;
                if (!promptMentionsOwnObject)
                {
                    var lastUserTurn = GetLastUserPromptText();
                    if (!string.IsNullOrEmpty(lastUserTurn))
                        detectionText = lastUserTurn + "\n" + prompt;
                }

                // Tier Free: NO confiar en la heurística de texto de ShouldUsePhases — su criterio de
                // "2+ objetos mencionados" solo mira knownObjectNames (inventario YA existente de la KB),
                // así que nunca dispara para el caso más común y más pesado: pedir crear varios objetos
                // NUEVOS de una (ninguno está todavía en el inventario). Bug real, reproducido: un pedido
                // de "creame 3 procedures..." se mandó entero en un solo turno continuo al modelo free,
                // que generó 18 acciones de una sola vez — esa generación larga es lo que el gateway free
                // corta a mitad de camino. Para Free, se descompone SIEMPRE antes de generar; si
                // DecomposeIntoPhases decide que hay una sola fase natural, no cambia nada del flujo.
                var tierForPhases = PhaseDetector.GetModelTier(_model);
                if (tierForPhases == ModelTier.Free || PhaseDetector.ShouldUsePhases(detectionText, _model, knownNames))
                {
                    // Decompose es una tarea de clasificación (arma un JSON de fases), no de escritura de
                    // código — usa el "Modelo del Agente" configurado (pensado para ser más rápido) en vez
                    // del modelo de chat elegido por el usuario, que puede ser un modelo pesado.
                    var decomposeModel = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel;
                    Log.Info($"[GxBrain] Descomponiendo en fases (tier={tierForPhases}, modelo={decomposeModel})...");
                    var phases = DecomposeIntoPhases(detectionText, decomposeModel);
                    if (phases != null && phases.Count >= 2)
                    {
                        var phasesJson  = JsonConvert.SerializeObject(phases);
                        var phasesExpl  = Msg.PhasesSplit(_language, phases.Count);
                        SaveHistory(prompt, phasesExpl);

                        // /autoaccept: este camino (decompose directo por heurística/tier Free) es OTRO
                        // punto de entrada del plan de fases, distinto al que arma _pendingChatPhasePlan
                        // (cuando el MODELO llama propose_phases como tool) — bug real, reproducido
                        // 2026-07-19: con /autoaccept activo, este camino IGUAL mostraba la tarjeta y
                        // esperaba el click manual de "Confirmar Plan", porque nunca chequeaba
                        // _autoAcceptActive. Mismo fix que el otro camino (ver más abajo en este archivo).
                        if (_autoAcceptActive)
        {
                            Log.Info("[GxBrain] /autoaccept: auto-confirmando plan de fases (" + phases.Count + " fase(s)).");
                            HandleConfirmPhasePlan(phasesJson);
                            // Bug real, reproducido 2026-07-19: mandar 'phasePlanJson' acá (igual que en el
                            // camino manual) hace que el panel IGUAL dibuje la tarjeta con botones
                            // Aprobar/Cancelar activos, aunque la fase 1 ya arrancó sola server-side — un
                            // click del usuario en esa tarjeta stale dispararía una SEGUNDA confirmación
                            // sobre fases que ya están avanzando. Con autoaccept no se manda la tarjeta.
                            return BuildPanelJson(phasesExpl, null, 0, 0, 0m);
                        }

                        SetPendingPlan(new PendingPlanInfo($"{phases.Count} fases"));
                        return BuildPanelJson(phasesExpl, null, 0, 0, 0m, phasePlanJson: phasesJson);
                    }
                    Log.Warn("[GxBrain] Descomposición falló o < 2 fases. Procesando sin fases.");
                }
            }

            // Validación del motor ANTES de armar/enviar nada. Si no está listo (sin modelo, serve no
            // iniciado), mensaje CLARO. NUNCA volcar el contexto en el chat.
            var engineError = ValidateEngineReady();
            if (engineError != null)
            {
                SaveHistory(prompt, engineError);
                return BuildPanelJson(engineError, 0, 0, 0m);
            }

            // 1. Armar el contexto que llega al LLM (el envelope).
            ContextEnvelope env = null;
            _messageCount++;
            try { env = _ctxSvc?.BuildPromptContext(prompt, _tone, _readTools, _writeTools, jsonActions: true, recentHistory: BuildRecentHistoryBlock(), messageCount: _messageCount, phaseObjectTypes: GetActivePhaseObjectTypes(), language: _language); }
            catch (Exception ex) { Log.Error("[GxBrain] Error armando contexto del prompt.", ex); }

            // Pedido explícito del usuario (2026-07-17): eliminar errores DESDE EL INICIO, no parchear
            // después de que GeneXus ya rechazó — se avisan los límites reales de la KB (descripción,
            // nombres de atributo/variable/objeto/tabla) en TODAS las solicitudes al LLM, no solo cuando
            // algo ya falló. Best-effort: si no hay KB activa o falla la lectura, sigue sin este bloque.
            string kbLimits = null;
            try { kbLimits = KbToolBase.BuildKbLimitsContextBlock(); }
            catch (Exception ex) { Log.Warn("[GxBrain] BuildKbLimitsContextBlock falló: " + ex.Message); }
            // Separado en dos bloques (pedido explícito del usuario 2026-07-19: la sesión de opencode
            // reutilizada turno a turno acumulaba el envelope COMPLETO en cada llamada, sin dedup —
            // hacia el turno N el modelo recibía N copias casi idénticas del system prompt/RAG/skills
            // apiladas, verificado en log como noReply acumulando ~95K chars). 'staticContext' (system
            // prompt + RAG/skill universal y del tipo detectado + límites de KB) rara vez cambia entre
            // turnos que siguen sobre el mismo tipo de objeto — OpenCodeHttpClient lo inyecta una sola
            // vez por combinación de contenido (hash), no en cada Run(). 'dynamicContext' (objeto en
            // foco, menciones, fase, historial compactado) sí cambia turno a turno y se manda siempre.
            var staticContext = string.IsNullOrEmpty(kbLimits)
                ? env?.StableMarkdown
                : kbLimits + "\n\n" + (env?.StableMarkdown ?? "");
            var dynamicContext = env?.FreshMarkdown;

            // 2. Enviar al LLM vía opencode serve (Chat → opencode → MCP).
            if (_llmClient != null)
            {
                // Botón "Detener": abre un turno cancelable de punta a punta (LLM + DryRun + ciclos de
                // Sentinel), no solo la llamada al LLM que esté en vuelo en el instante del clic — antes
                // CancelRun() solo tenía efecto si justo caía dentro de un Run() en curso; si caía en
                // medio de DryRun (100% síncrono contra el SDK de GeneXus), el pedido se perdía y el
                // turno seguía. El finally de abajo cierra el turno siempre (éxito, error o cancelación).
                var turnKey   = sessionIdOverride ?? (_chatSessionId ?? _session.SessionId);
                var turnToken = _llmClient.BeginTurn(turnKey);
                try
                {
                    // Este mismo ProcessPrompt lo llama tanto el chat interactivo directo (sessionIdOverride
                    // null) como ExecuteNextPhase (sessionIdOverride = "...::phaseN::runId[::retry]") — sin
                    // distinguirlo en el log, un timeout acá era indistinguible de uno del chat normal salvo
                    // cruzando a mano el SessionId contra otras líneas (ambiguo con llamadas concurrentes,
                    // causó una atribución real equivocada — pedido explícito del usuario 2026-07-19: que
                    // quede clarísimo en el log de dónde vino cada llamada).
                    var callPurpose = turnKey.IndexOf("::phase", StringComparison.OrdinalIgnoreCase) < 0
                        ? "chat"
                        : (turnKey.IndexOf("::retry", StringComparison.OrdinalIgnoreCase) >= 0 ? "phase-retry" : "phase");
                    var opts = new LlmRunOptions
                    {
                        SessionId      = turnKey,
                        AgentType      = null,            // agente default de opencode
                        Model          = _model,
                        Purpose        = callPurpose,
                        StaticContext  = staticContext,    // system prompt + RAG/skill del tipo + límites KB (dedup por contenido)
                        DynamicContext = dynamicContext    // objeto en foco + menciones + fase + historial compactado (siempre fresco)
                    };
                    // Timeout configurable: si el modelo no responde en N seg, se corta y se avisa (nunca cuelga).
                    _llmClient.TimeoutSeconds = (_gxSettings != null && _gxSettings.ChatTimeoutSeconds > 0)
                        ? _gxSettings.ChatTimeoutSeconds : 300;
                    // Marca la ventana en la que un write tool / apply_plan / diff disparado por MCP mientras
                    // esta llamada está en vuelo pertenece al motor embebido de Chat (y por lo tanto debe
                    // postear al panel). Fuera de esta ventana, cualquier llamada MCP es de Terminal.
                    LlmResponse resp;
                    _chatTurnActive = true;
                    try { resp = _llmClient.Run(opts, prompt); }
                    finally { _chatTurnActive = false; }

                    // El modelo llamó propose_phases (tool MCP) durante ESTE turno con origin=chat —
                    // le adjuntamos la tarjeta real (botones) en vez de confiar en que su texto final
                    // la describa bien y en que sepa llamar confirm_phases solo cuando el usuario diga
                    // que sí. Toma prioridad sobre cualquier otra acción que el modelo haya devuelto.
                    if (_pendingChatPhasePlan != null && _pendingChatPhasePlan.Count >= 2)
                    {
                        var pendingPhases = _pendingChatPhasePlan;
                        var pendingJson   = JsonConvert.SerializeObject(pendingPhases);
                        var pendingExpl   = Msg.PhasesSplit(_language, pendingPhases.Count);
                        SaveHistory(prompt, pendingExpl, null, resp.TokensIn, resp.TokensOut, resp.CostUsd);

                        // /autoaccept: en vez de mostrar la tarjeta y esperar el click de "Aprobar Plan de
                        // Fases", confirma el plan de fases ya mismo — arranca la fase 1 sola. El propio
                        // encadenado de fases (TryAdvancePhaseAfterApply) vuelve a pasar por este mismo
                        // camino en cada fase siguiente, así que mientras _autoAcceptActive siga en true
                        // (se apaga recién cuando no queda ninguna fase más) cada fase se sigue
                        // auto-aprobando sola, sin intervención.
                        if (_autoAcceptActive)
                        {
                            Log.Info("[GxBrain] /autoaccept: auto-confirmando plan de fases (" + pendingPhases.Count + " fase(s)).");
                            HandleConfirmPhasePlan(pendingJson);
                            // Mismo bug que el otro camino de fases (ver comentario ahí, arriba en este
                            // archivo): con autoaccept no se manda 'phasePlanJson' — una tarjeta con
                            // botones activos sobre fases que YA arrancaron dispararía una segunda
                            // confirmación si el usuario llega a tocarla.
                            return BuildPanelJson(pendingExpl, null, resp.TokensIn, resp.TokensOut, resp.CostUsd);
                        }

                        SetPendingPlan(new PendingPlanInfo($"{pendingPhases.Count} fases"));
                        return BuildPanelJson(pendingExpl, null, resp.TokensIn, resp.TokensOut, resp.CostUsd,
                            phasePlanJson: pendingJson);
                    }

                    var expl = resp.Explanation;
                    // Tabla armada por código, nunca por el LLM: elimina el riesgo de HTML/JSON roto
                    // por contenido tabular largo, sin importar qué tan bueno o malo sea el modelo.
                    var tableHtml = TableRenderer.Render(resp.Table);
                    if (!string.IsNullOrEmpty(tableHtml))
                        expl = (expl ?? "") + "<br><br>" + tableHtml;
                    var actions = resp.Actions ?? new System.Collections.Generic.List<ToolCallEntry>();

                    // Las LECTURAS que el LLM haya puesto por error en 'actions' (ej. open_kb_objects) se
                    // ejecutan directo, SIN aprobación ni diff. Quedan las ESCRITURAS y las tools de plan
                    // (validate_plan / apply_plan), que ExecuteReadsKeepWrites preserva.
                    var hadActions = actions.Count > 0;
                    if (actions.Count > 0)
                        actions = ExecuteReadsKeepWrites(actions);

                    // Bug reproducido en log: el modelo cortó el turno pidiendo contexto (gxbrain_get_context)
                    // sin llegar a proponer la escritura real en la misma respuesta ("finish":"stop" con solo
                    // esa lectura). La lectura se ejecuta arriba, pero el resultado se descarta y el turno
                    // termina sin ninguna escritura — quien llamó (fase o chat) lo interpreta como fallo
                    // aunque el modelo solo necesitaba un empujón para terminar con lo que acababa de leer.
                    // Un solo reintento en la MISMA sesión (ya tiene el contexto inyectado) alcanza.
                    if (hadActions && actions.Count == 0)
                    {
                        Log.Info("[GxBrain] Turno terminó solo con lectura(s), sin escrituras — reintentando con nudge.");
                        var nudge = "Ya tienes el resultado de la lectura que pediste (arriba en el historial). " +
                                    "Ahora completa el pedido: responde de nuevo en el mismo formato JSON, esta " +
                                    "vez con las acciones de ESCRITURA reales (create_object, add_variable, " +
                                    "set_part_content, etc.) para cumplirlo. No vuelvas a pedir contexto.";
                        LlmResponse resp2;
                        _chatTurnActive = true;
                        try { resp2 = _llmClient.Run(opts, nudge); }
                        finally { _chatTurnActive = false; }
                        var actions2 = resp2.Actions ?? new System.Collections.Generic.List<ToolCallEntry>();
                        if (actions2.Count > 0) actions2 = ExecuteReadsKeepWrites(actions2);
                        if (actions2.Count > 0)
                        {
                            resp    = resp2;
                            actions = actions2;
                            expl    = resp2.Explanation;
                            var tableHtml2 = TableRenderer.Render(resp2.Table);
                            if (!string.IsNullOrEmpty(tableHtml2))
                                expl = (expl ?? "") + "<br><br>" + tableHtml2;
                        }
                    }

                    // Flujo de plan: el modelo devolvió validate_plan/apply_plan, o escrituras crudas.
                    // Resolvemos las acciones VALIDADAS y las mostramos en el chat con BOTONES aprobar/
                    // rechazar (decisión del usuario en el chat). Al confirmar, HandleApprove aplica (diff
                    // si es modificación, ejecuta si es creación).
                    var planAction = actions.FirstOrDefault(a => IsPlanTool(a?.Tool));
                    System.Collections.Generic.List<ToolCallEntry> planActions = null;
                    string planExpl = expl;
                    int? sentinelCyclesUsed = null;   // ciclos de corrección de Sentinel, si intervino (BudgetManager)
                    if (planAction != null)
                    {
                        var pr = ResolvePlanActionsForChat(planAction, turnToken);
                        planActions = pr.Item1;
                        if (!string.IsNullOrWhiteSpace(pr.Item2)) planExpl = pr.Item2;
                    }
                    else if (actions.Count > 0)
                    {
                        var vc = ValidateAndCorrect(actions, expl, turnToken);
                        planActions = vc.Item1;
                        planExpl    = vc.Item2;
                        sentinelCyclesUsed = vc.Item3;
                        // Dependencias reales (ver DryRunEngine) que ESTA validación comprometió contra la
                        // KB real antes de mostrar la tarjeta — guardadas para poder revertirlas si el
                        // usuario rechaza el plan (ver RollbackPendingRealDependencyCommits).
                        _pendingRealDependencyCommits = _lastValidateAndCorrectDryRun?.RealDependencyCommits;
                    }
                    else if (_validatedPlans.Count > 0)
                    {
                        // Red de seguridad: el modelo llamó a validate_plan (MCP) como TOOL durante su
                        // razonamiento — quedó un plan ya corregido y validado en _validatedPlans (Clear()
                        // al inicio de este turno, así que cualquier entrada es de ESTE turno) — pero su
                        // respuesta final no lo volvió a incluir en 'actions' (falla de instrucción, no de
                        // validación). Sin esto, el plan se pierde: queda solo el texto, sin botón para
                        // aprobar/rechazar, y en fases el orquestador aborta creyendo que no hubo plan.
                        var stray = _validatedPlans.Values.FirstOrDefault();
                        if (stray != null && stray.Count > 0)
                        {
                            Log.Warn("[GxBrain] El modelo llamó validate_plan pero no devolvió el plan en su respuesta final. Recuperado desde _validatedPlans.");
                            planActions = stray;
                        }
                    }

                    // Con una fase activa, el modelo puede traer acciones para objetos que NO son los de
                    // esta fase — no porque quiera saltarse el orden, sino porque herramientas como
                    // get_context traen igual el historial completo del chat persistido (independiente
                    // de que la sesión de opencode esté aislada por fase), y el modelo "se entera" del
                    // pedido original completo y decide resolverlo todo de una. Filtramos acá: solo pasan
                    // las acciones sobre los objetos que ESTA fase declaró.
                    if (planActions != null)
                        planActions = FilterActionsToCurrentPhase(planActions, ref planExpl);

                    // Resumen limpio SIEMPRE, sin importar qué camino armó el plan — nunca confiar en el
                    // texto crudo del modelo o de la tool (puede traer jerga interna tipo "SourcePart",
                    // planId, o simplemente no mostrar el código real). Reconstruido acá, uniforme.
                    if (planActions != null && planActions.Count > 0)
                        planExpl = BuildCleanPlanExplanation(planActions);

                    if (planActions != null)
                    {
                        planExpl = SanitizeHistoryText(planExpl);
                        var actionsInner = planActions.Count > 0
                            ? SerializePlanActions(planActions)
                            : null;
                        SaveHistory(prompt, planExpl, actionsInner, resp.TokensIn, resp.TokensOut, resp.CostUsd, sentinelCyclesUsed);
                        FireBackgroundTurnSummary(opts.SessionId, prompt, planExpl);
                        var planUsage = GetSessionUsageStats();

                        // /autoaccept: en vez de armar la tarjeta y esperar el click de "Confirmar Plan",
                        // aprueba ya mismo (mismo camino que dispara el botón: crea directo, o abre el
                        // diff — que a su vez, con _autoAcceptActive en true, se auto-aprueba solo en
                        // ShowDiffBlocking sin mostrar ninguna ventana). TryAdvancePhaseAfterApply (llamado
                        // desde HandleApprove) apaga _autoAcceptActive solo cuando ya no queda ninguna fase
                        // más — si esto era una fase intermedia de un plan de fases, sigue prendido para la
                        // fase siguiente.
                        bool autoApproved = false;
                        if (actionsInner != null && _autoAcceptActive)
                        {
                            Log.Info("[GxBrain] /autoaccept: auto-confirmando plan (" + planActions.Count + " acción(es)).");
                            HandleApprove(actionsInner);
                            autoApproved = true;
                        }
                        else if (actionsInner != null)
                        {
                            var objNames = GroupActionsByObject(planActions).Keys
                                .Select(k => k.objName).Where(n => !string.IsNullOrEmpty(n)).Distinct();
                            SetPendingPlan(new PendingPlanInfo(string.Join(", ", objNames)));
                        }

                        // Bug real, reproducido 2026-07-19 (mismo patrón que el plan de fases, ver
                        // comentarios más arriba en este archivo): mandar 'actionsInner' acá dibuja SIEMPRE
                        // la tarjeta con botones Confirmar/Cancelar, aunque autoaccept ya haya llamado
                        // HandleApprove — un click del usuario en esa tarjeta stale reaplicaría el plan.
                        // Con autoaccept, no se manda.
                        return BuildPanelJson(planExpl, autoApproved ? null : actionsInner,
                            planUsage != null ? (int)planUsage.TokensIn : resp.TokensIn,
                            planUsage != null ? (int)planUsage.TokensOut : resp.TokensOut,
                            planUsage?.CostUsd ?? resp.CostUsd);
                    }

                    // 3) Respuesta informativa (sin acciones). El chat NUNCA muestra JSON crudo; guardamos
                    //    el TEXTO limpio (conserva markdown y código) para mostrarlo igual desde el caché.
                    //    Si el LLM devolvió explanation vacía o mínima a un prompt largo, es posible atasco:
                    //    se informa al usuario para que decida si iniciar nueva conversación.
                    if (!string.IsNullOrEmpty(prompt) && prompt.Trim().Length > 30
                        && (string.IsNullOrWhiteSpace(expl) || expl.Trim().Length < 80))
                    {
                        Log.Warn("[GxBrain] LLM respondió sin explanation sustantiva a prompt largo (" + prompt.Trim().Length + " chars). Posible atasco — informando al usuario.");
                        if (string.IsNullOrWhiteSpace(expl))
                            expl = Msg.NoSubstantiveResponse(_language);
                    }
                    expl = SanitizeHistoryText(expl);
                    SaveHistory(prompt, expl, null, resp.TokensIn, resp.TokensOut, resp.CostUsd);
                    var infoUsage = GetSessionUsageStats();
                    var panelJson = BuildPanelJson(expl, null,
                        infoUsage != null ? (int)infoUsage.TokensIn : resp.TokensIn,
                        infoUsage != null ? (int)infoUsage.TokensOut : resp.TokensOut,
                        infoUsage?.CostUsd ?? resp.CostUsd);
                    // Llamadas de fase tampoco GUARDAN caché — bypassCache solo evita la lectura (lo
                    // reusa /nocache, que sí quiere refrescar el caché después). Una fase nunca debe
                    // dejar nada en caché: por diseño esas respuestas no son reutilizables entre corridas.
                    if (_cache != null && cacheKey != null && sessionIdOverride == null)
                    {
                        try { _cache.Set(cacheKey, PackCache(expl, null)); }
                        catch (Exception ex) { Log.Warn("[GxBrain] Cache Set: " + ex.Message); }
                    }
                    FireBackgroundTurnSummary(opts.SessionId, prompt, expl);
                    return panelJson;
                }
                catch (OperationCanceledException)
                {
                    // Botón "Detener" del usuario — no es un fallo del LLM, no corresponde ClassifyLlmError.
                    Log.Info("[GxBrain] Prompt cancelado por el usuario.");
                    var cancelMsg = Msg.OperationCancelled(_language);
                    SaveHistory(prompt, cancelMsg);
                    return BuildPanelJson(cancelMsg, 0, 0, 0m);
                }
                catch (Exception ex)
                {
                    // El LLM falló (sin API key, sin cuota, red, etc.). Mensaje CLARO según el error.
                    // JAMÁS volcar el contexto en el chat.
                    Log.Error("[GxBrain] LLM (opencode) falló.", ex);
                    var errMsg = ClassifyLlmError(_model, ex, _language);
                    SaveHistory(prompt, errMsg);
                    return BuildPanelJson(errMsg, 0, 0, 0m);
                }
                finally
                {
                    _llmClient.EndTurn(turnKey);
                }
            }

            // Motor LLM no disponible. NUNCA mostrar el contexto: solo un mensaje claro.
            var notReady = Msg.AiEngineUnavailableRetry(_language);
            SaveHistory(prompt, notReady);
            return BuildPanelJson(notReady, 0, 0, 0m);
        }

        // Dispara EN SEGUNDO PLANO (Task.Run, no bloquea la respuesta ya devuelta al usuario) una
        // COMPACTACIÓN del historial de la sesión con el mismo agente liviano de fases (sin tools).
        // En vez de resumir solo el turno nuevo y acumularlo en una lista con tope (versión anterior:
        // MaxSummaryLines descartaba las líneas más viejas sin que ningún LLM las viera), se le pasa al
        // LLM el resumen acumulado ACTUAL + el turno nuevo COMPLETO (sin truncar) y se le pide un
        // resumen actualizado que integre ambos, preservando todo el detalle técnico relevante
        // (nombres de objetos/atributos, decisiones, causas de error) — SIN pedirle un largo fijo.
        // Pedido explícito del usuario (2026-07-19): "perder información es catastrófico"; ningún corte
        // por caracteres/líneas es aceptable como mecanismo de nuestro código — el propio modelo decide
        // qué sigue siendo relevante turno a turno. Ese resumen reemplaza (no acumula) el anterior, y es
        // lo que se manda como '## Historial' en cada prompt (ver BuildRecentHistoryBlock) en vez de los
        // turnos crudos completos de la sesión — eso es lo que hacía crecer el contexto sin límite.
        // Al correr DESPUÉS de que el usuario ya tiene su respuesta, esta llamada extra nunca se nota
        // como demora.
        private void FireBackgroundTurnSummary(string sessionKey, string userPrompt, string responseText)
        {
            if (_llmClient == null || string.IsNullOrWhiteSpace(userPrompt)) return;
            var capturedModel = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel;
            var previousSummary = _llmClient.GetSessionSummary(sessionKey);
            Task.Run(() =>
            {
                try
                {
                    var summaryPrompt =
                        "Tu tarea es mantener actualizado un resumen de continuidad de esta conversación " +
                        "(no hay límite de longitud: escribí lo que haga falta para no perder ningún dato " +
                        "técnico relevante — nombres de objetos/atributos/variables, decisiones tomadas, " +
                        "causas reales de errores encontrados). Sin nombres técnicos internos de GxBrain " +
                        "(tools, planId, DryRun, Sentinel).\n\n" +
                        (string.IsNullOrWhiteSpace(previousSummary)
                            ? "Todavía no hay resumen previo — generá el primero a partir de este turno.\n\n"
                            : "Resumen previo (de los turnos anteriores):\n" + previousSummary + "\n\n") +
                        "Turno nuevo a integrar:\n" +
                        "Pedido: " + userPrompt + "\n" +
                        "Resultado: " + (responseText ?? "") + "\n\n" +
                        "Responde ÚNICAMENTE el resumen actualizado (el previo + este turno, integrado), " +
                        "sin comillas, sin numerarlo, sin explicar qué cambiaste.";

                    var opts = new LlmRunOptions
                    {
                        SessionId = (sessionKey ?? "__default__") + "::turn-summary::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        AgentType = PhaseDecomposeAgent,
                        Model     = capturedModel,
                        Purpose   = "turn-summary",
                    };
                    var resp = _llmClient.Run(opts, summaryPrompt);
                    var summary = (resp?.Explanation ?? "").Trim().Trim('"');
                    if (!string.IsNullOrWhiteSpace(summary))
                        _llmClient.SetSessionSummary(sessionKey, summary);
                }
                catch (Exception ex)
                {
                    // Best-effort — nunca debe afectar al usuario, ya recibió su respuesta hace rato.
                    Log.Warn("[GxBrain] FireBackgroundTurnSummary falló (no crítico): " + ex.Message);
                }
            });
        }
    }
}
