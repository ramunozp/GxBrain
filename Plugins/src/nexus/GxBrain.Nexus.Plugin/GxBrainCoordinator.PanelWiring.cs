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
        public void WireIePanel(GxBrainIePanel panel)
        {
            if (panel == null) return;
            GxBrain.Nexus.Panel.GxBrainIePanel.Pending = null;
            _iePanel = panel;
            _historySentToIe = false;
            panel.GetWorkDir = () => GxBrainDir();
            panel.GetModelsJson = () => GetModelsArrayJson(false);

            panel.OnProcessMessage = (json) =>
            {
                try
                {
                    var msg = JObject.Parse(json);
                    var type = (string)msg["type"];
                    var id   = (string)msg["id"];
                    var prms = msg["params"] as JObject;

                    // Login obligatorio: sin sesión solo pasan los mensajes que permiten iniciarla.
                    if (RejectPanelMessageWithoutLogin(panel, type, id)) return;

                    switch (type)
                    {
                        case "getModels":
                            SendInitModels(panel, true);
                            break;
                        case "loginStart":
                        case "loginLogout":
                        case "loginRefresh":
                        case "loginCopyCode":
                            HandleLoginPanelMessage(type);
                            break;
                        case "init":
                            PushLoginState();
                            if (!IsSessionAllowed()) break; // sin sesión solo se pinta la tarjeta de login
                            EnsureSettings();
                            SendInitModels(panel, false);
                            panel.SendToJs(new { type = "initSettings", settings = BuildSettingsJson() });
                            EnsureContextBuildStarted();
                            if (!string.IsNullOrWhiteSpace(_toneId))
                                EnsureThinkingPhrases(_toneId);
                            break;
                        case "sendPrompt":
                            var text = (string)prms?["text"];
                            if (!string.IsNullOrEmpty(text))
                            {
                                if (_phaseOrch != null && _phaseOrch.IsActive)
                                {
                                    panel.SendToJs(new { type = "response", id, json = BuildPanelJson(Msg.PhasesRunningWait(_language), null, 0, 0, 0m) });
                                    break;
                                }
                                var capturedId = id;
                                var capturedPanel = panel;
                                var phrase = PickThinkingPhrase();
                                capturedPanel.SendToJs(new { type = "thinking", text = phrase });
                                Task.Run(() =>
                                {
                                    var result = ProcessPrompt(text);
                                    AccumulateFromResponse(result);
                                    SendStatsToIe();
                                    capturedPanel.SendToJs(new { type = "response", id = capturedId, json = result });
                                });
                            }
                            break;
                        case "setModel":
                            var model = (string)prms?["model"];
                            if (!string.IsNullOrWhiteSpace(model))
                            {
                                EnsureSettings();
                                // Pedido explícito del usuario (2026-07-19): sin este log, un cambio de
                                // ChatModel a mitad de sesión (ej. de un modelo pro a uno free) quedaba
                                // invisible — solo se veía el efecto (otro modelo en las llamadas
                                // siguientes) sin ningún rastro de que alguien lo cambió ni cuándo.
                                Log.Info($"[GxBrain] ChatModel cambiado desde el panel: '{_model}' → '{model}'.");
                                _model = model; _gxSettings.ChatModel = model; _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings); LoadStatsForModel(model); SendStatsToIe();
                            }
                            break;
                        // Combo al lado del selector de modelo principal — nivel de razonamiento del
                        // agente "build". Igual patrón que setModel: se guarda YA (no queda atado al
                        // guardado en lote de _cfg del modal de Ajustes), y se re-escribe opencode.json
                        // para que el próximo turno lo tome. Nota: como el resto de la config de
                        // opencode.json, si el serve ya está corriendo puede necesitar reiniciarse para
                        // que el cambio quede realmente activo (mismo caso que reasoningEffort de
                        // phase-decompose, ya documentado).
                        case "setReasoningEffort":
                            var reasoningLevel = (string)prms?["level"];
                            var validLevels = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "none", "low", "medium", "high" };
                            if (!string.IsNullOrWhiteSpace(reasoningLevel) && validLevels.Contains(reasoningLevel))
                            {
                                EnsureSettings();
                                _reasoningEffort = reasoningLevel;
                                _gxSettings.ReasoningEffort = reasoningLevel;
                                _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings);
                                try
                                {
                                    var gxBrainDirForReasoning = GxBrainDir();
                                    EnsureOpencodeConfig(gxBrainDirForReasoning, ComputeChatConfigDir(gxBrainDirForReasoning), ResolveMcpPort(gxBrainDirForReasoning));
                                }
                                catch (Exception ex) { Log.Warn("[GxBrain] setReasoningEffort: no se pudo re-escribir opencode.json: " + ex.Message); }
                                Log.Info($"[GxBrain] reasoningEffort del agente build cambiado a '{reasoningLevel}'.");
                            }
                            break;
                        case "confirmPlan":
                            var aj = (string)prms?["aj"];
                            if (!string.IsNullOrEmpty(aj))
                            {
                                // HandleApprove ahora puede bloquear (ShowDiffBlocking espera el click del
                                // usuario en la ventana de diff). Este handler corre en el hilo de UI del
                                // WebBrowser (window.external) — bloquear AQUÍ significa que el propio hilo
                                // de UI queda esperando una acción que se despacha... al hilo de UI. Deadlock
                                // total, GeneXus se cuelga entero. Tiene que correr en background.
                                var capturedId = id;
                                var capturedPanel = panel;
                                System.Threading.Tasks.Task.Run(() =>
                                {
                                    var ok = HandleApprove(aj);
                                    capturedPanel.SendToJs(new { type = "response", id = capturedId, json = JsonConvert.SerializeObject(new { ok }) });
                                });
                            }
                            break;
                        case "cancelPlan":
                            // El usuario descartó el plan (botón ✗ Cancelar) — deja de estar pendiente,
                            // así un pedido nuevo no queda bloqueado esperando una tarjeta que ya no importa.
                            // Punto de resolución de plan (D2/C7): el usuario canceló — capturar los
                            // objetos afectados ANTES de limpiar, para poder re-despachar cualquier
                            // agente pospuesto que esperaba a este plan puntual.
                            var cancelledPending = GetPendingPlan();
                            ClearPendingPlan();
                            if (cancelledPending?.AffectedObjectKeys != null)
                            {
                                foreach (var key in cancelledPending.AffectedObjectKeys)
                                {
                                    var parts = (key ?? "").Split(new[] { "::" }, StringSplitOptions.None);
                                    if (parts.Length == 2 && !string.IsNullOrEmpty(parts[1]))
                                        ReleaseAgentsWaitingForObject(parts[0], parts[1]);
                                }
                            }
                            // Bug real, reproducido (2026-07-23): el botón "Cancelar" es el mismo
                            // componente tanto para la tarjeta inicial de "plan de fases" (antes de
                            // confirmarla) como para la tarjeta de "acciones" que se muestra DURANTE una
                            // fase ya en curso (ver FinishTurnWithPlanActions/SetPendingPlan en Chat.cs).
                            // Antes, cancelar la tarjeta de acciones de una fase en curso solo limpiaba
                            // _pendingPlan — _phaseOrch quedaba activo para siempre (nadie lo cerraba), y
                            // FilterActionsToCurrentPhase descartaba en silencio TODAS las acciones de
                            // cualquier prompt siguiente que no fuera de esa misma fase: el usuario veía
                            // solo texto, sin tarjeta, indistinguible en la práctica de "el chat no
                            // responde". Mismo criterio que ya usa HandleApprove al rechazar un diff
                            // dentro de una fase (Approve.cs, línea ~127): Abort() (sin revertir la KB) —
                            // las fases anteriores ya aplicadas permanecen. Si la tarjeta cancelada era la
                            // inicial de "plan de fases" (todavía sin confirmar), _phaseOrch.IsActive es
                            // false aquí y este bloque no hace nada — comportamiento sin cambios para ese caso.
                            if (_phaseOrch != null && _phaseOrch.IsActive)
                            {
                                var phNum = _phaseOrch.CurrentPhase?.Number ?? 0;
                                // Capturar ANTES de Abort() (que vacía el estado interno): fix 2026-07-24,
                                // este punto no liberaba NINGÚN agente pospuesto de fases anteriores —
                                // quedaban encolados para siempre tras cancelar la tarjeta.
                                var allPhasesSnapshot = _phaseOrch.AllPhases;
                                _phaseOrch.Abort();
                                ReleaseAgentsForAllPhases(allPhasesSnapshot);
                                DispatchDeferredAgentsFromCoordinator();
                                Log.Warn($"[GxBrain/Phase] cancelPlan con fase {phNum} activa — plan de fases abortado (sin reversión automática).");
                                PostFirst($"Fase {phNum} cancelada. Plan de fases abortado. Las fases anteriores ya aplicadas permanecen (sin reversión automática).");
                            }
                            panel.SendToJs(new { type = "response", id, json = JsonConvert.SerializeObject(new { ok = true }) });
                            break;
                        case "stopPrompt":
                            // Botón "Detener" durante 'pensando...': corta el prompt en curso (LLM +
                            // ciclos de Sentinel) para que el panel quede libre de inmediato — antes la
                            // única forma de interrumpirlo era cerrar GeneXus. El propio Task.Run de
                            // 'sendPrompt' recibe la OperationCanceledException, ProcessPrompt la
                            // convierte en el mensaje "⏹ Operación cancelada." y llega solo por su cauce
                            // normal — aquí solo hace falta pedir la cancelación y confirmar el pedido.
                            //
                            // Bug real, reproducido: el turno de chat en sí usa _chatSessionId como clave
                            // de sesión ante OpenCodeHttpClient, PERO Sentinel (ValidateAndCorrect →
                            // SentinelSvc.AskLlmToCorrect) llama a Run() con _session.SessionId — una clave
                            // DISTINTA. Como la mayoría del tiempo de espera real ocurre justo en la
                            // corrección de Sentinel (ciclos largos), cancelar solo _chatSessionId fallaba
                            // en silencio casi siempre: no encontraba ningún CTS activo con esa clave. Se
                            // intentan ambas — cancelar una clave sin llamada activa es un no-op inocuo.
                            Log.Info($"[GxBrain] stopPrompt recibido. Intentando cancelar sesiones chat='{_chatSessionId}' kb='{_session.SessionId}'.");
                            var stoppedChat = _llmClient?.CancelRun(_chatSessionId ?? _session.SessionId) ?? false;
                            var stoppedKb   = _llmClient?.CancelRun(_session.SessionId) ?? false;
                            var stoppedOk   = stoppedChat || stoppedKb;
                            Log.Info($"[GxBrain] stopPrompt resultado: chat={stoppedChat} kb={stoppedKb}.");
                            // Pedido explícito del usuario (2026-07-19): que "Detener" tenga el mismo efecto
                            // sobre los procesos de GxBrain que cerrar y reabrir GeneXus — no alcanza con
                            // pedirle cortésmente a opencode que pare (CancelRun arriba), matamos el proceso
                            // entero. En background: Stop() espera hasta 3s el exit y Start() hasta 45s la
                            // señal de listo, no se puede bloquear aquí el hilo de UI del panel con eso.
                            var capturedLlmClient = _llmClient;
                            System.Threading.Tasks.Task.Run(() => capturedLlmClient?.KillAndRestartServe());
                            panel.SendToJs(new { type = "response", id, json = JsonConvert.SerializeObject(new { ok = stoppedOk }) });
                            break;
                        case "confirmPhasePlan":
                            var phJson = (string)prms?["phases"];
                            if (!string.IsNullOrEmpty(phJson))
                            {
                                var phOk = HandleConfirmPhasePlan(phJson);
                                panel.SendToJs(new { type = "response", id, json = JsonConvert.SerializeObject(new { ok = phOk }) });
                            }
                            else
                            {
                                panel.SendToJs(new { type = "response", id, json = JsonConvert.SerializeObject(new { ok = false }) });
                            }
                            break;
                        case "confirmDocsSections":
                            var dpsView     = (string)prms?["view"];
                            var dpsFuncArr  = prms?["funcional"] as JArray;
                            var dpsTecArr   = prms?["tecnico"] as JArray;
                            var dpsSketch   = (bool?)prms?["sketch"] ?? false;
                            var dpsAnimate  = (bool?)prms?["animate"] ?? true;
                            var dpsShadow   = (bool?)prms?["shadow"] ?? false;
                            if (!string.IsNullOrEmpty(dpsView))
                            {
                                var dpsFunc = dpsFuncArr?.Select(t => (string)t).ToList();
                                var dpsTec  = dpsTecArr?.Select(t => (string)t).ToList();
                                var dpsMsg  = ConfirmDocsSections(dpsView, dpsFunc, dpsTec, dpsSketch, dpsAnimate, dpsShadow);
                                // Mismo bug de fondo que el picker (ver DetectDocsRequest en
                                // Chat.cs): esta confirmación tampoco pasaba por SaveHistory —
                                // se guarda aquí también para que el historial de una sesión de
                                // generación de reportes no quede completamente vacío.
                                var dpsSectionsCount = (dpsFunc?.Count ?? 0) + (dpsTec?.Count ?? 0);
                                SaveHistory(Msg.ConfirmedDocsGeneration(_language, dpsView, dpsSectionsCount), dpsMsg);
                                panel.SendToJs(new { type = "response", id, json = BuildPanelJson(dpsMsg, 0, 0, 0m) });
                            }
                            else
                            {
                                panel.SendToJs(new { type = "response", id, json = BuildPanelJson(Msg.ViewNotSpecified(_language), 0, 0, 0m) });
                            }
                            break;
                        case "saveApiKey":
                            var provApi = (string)prms?["provider"];
                            var keyApi  = (string)prms?["key"];
                            if (!string.IsNullOrEmpty(provApi) && !string.IsNullOrEmpty(keyApi))
                            { EnsureSettings(); _settingsSvc.SaveApiKey(provApi, keyApi); WriteOpencodeAuthKey(provApi, keyApi); }
                            panel.SendToJs(new { type = "response", id, json = "true" });
                            break;
                        case "saveSettings":
                            var settingsJson = (string)prms?["settings"];
                            if (!string.IsNullOrEmpty(settingsJson)) HandleSaveSettings(settingsJson);
                            break;
                        case "checkAuth":
                            var provCk = (string)prms?["provider"];
                            var rowCk  = (string)prms?["row"] ?? "chat";
                            if (!string.IsNullOrEmpty(provCk))
                            { EnsureSettings(); var hasKey = HasOpencodeAuthKey(provCk) || !string.IsNullOrEmpty(_settingsSvc.GetApiKey(provCk)); panel.SendToJs(new { type = "keyStatus", row = rowCk, ok = hasKey, provider = provCk }); }
                            break;
                        case "newSession":
                            _messageCount = 0;
                            // "Nueva sesión" tiene que resetear TODO, no solo el historial visual — si
                            // había una fase activa (ej. colgada, la razón más probable de que alguien
                            // busque escapar con este botón), seguía corriendo en segundo plano aunque la
                            // sesión visual fuera "nueva". La aborta con rollback antes de arrancar de cero.
                            // Fix 2026-07-24: antes solo capturaba CurrentPhase.ObjectNames (la fase en
                            // curso), dejando encolados para siempre los agentes pospuestos de fases
                            // YA APLICADAS de este mismo plan (RollbackAllPhases las revierte igual, pero
                            // el bloqueo por objeto seguía "activo" hasta liberarlas explícitamente).
                            var newSessionAllPhases = _phaseOrch?.AllPhases;
                            if (_phaseOrch != null && _phaseOrch.IsActive)
                            {
                                // En segundo plano: el rollback espera a la acción en curso y este es el
                                // hilo de UI. Los agentes pospuestos se liberan recién cuando termina.
                                var abortedPhases = newSessionAllPhases;
                                newSessionAllPhases = null;
                                System.Threading.Tasks.Task.Run(() =>
                                {
                                    try
                                    {
                                        var reverted = _phaseOrch.RollbackAllPhases(_session, _toolsWrapper, out var pending);
                                        _createdInRequest.Clear(); // igual que abort_phases: lo revertido ya no es "creado en este pedido"
                                        Log.Warn($"[GxBrain] Nueva sesión pedida con fase activa — abortada. Revertidas {reverted} operación(es), {pending.Count} sin deshacer.");
                                        if (pending.Count > 0)
                                            PostFirst(Msg.PhasesRevertedPartial(_language, reverted, string.Join("; ", pending)));
                                        ReleaseAgentsForAllPhases(abortedPhases);
                                        DispatchDeferredAgentsFromCoordinator();
                                    }
                                    catch (Exception ex) { Log.Error("[GxBrain] Nueva sesión: rollback de fases.", ex); }
                                });
                            }
                            // Punto de resolución de plan (D2/C7): "Nueva sesión" abandona cualquier plan
                            // pendiente y cualquier fase activa — capturar objetos ANTES de limpiar.
                            var newSessionPending = GetPendingPlan();
                            ClearPendingPlan();
                            if (newSessionPending?.AffectedObjectKeys != null)
                                foreach (var key in newSessionPending.AffectedObjectKeys)
                                {
                                    var parts = (key ?? "").Split(new[] { "::" }, StringSplitOptions.None);
                                    if (parts.Length == 2 && !string.IsNullOrEmpty(parts[1]))
                                        ReleaseAgentsWaitingForObject(parts[0], parts[1]);
                                }
                            ReleaseAgentsForAllPhases(newSessionAllPhases);
                            DispatchDeferredAgentsFromCoordinator();
                            try { if (_memory != null) _chatSessionId = _memory.NewSessionWithEnv(_session.KbPath, _session.EnvironmentPath); }
                            catch (Exception ex) { Log.Warn("[GxBrain] IeNewSession: " + ex.Message); }
                            // Vuelve al gate de "Iniciar chat" (ver newSess() en IeChatHtmlBuilder) — los
                            // agentes de fondo no deben correr de nuevo hasta que se confirme ese clic.
                            _chatStartedForAgents = false;
                            break;
                        case "chatStarted":
                            // Pedido explícito del usuario (2026-07-29): recién aquí el motor de agentes
                            // (TriggerAgents) empieza a disparar de verdad — antes solo estaba oculta la
                            // parte visual (ver _chatStarted en IeChatHtmlBuilder), pero el motor corría
                            // igual por atrás desde que arrancaba el coordinator.
                            _chatStartedForAgents = true;
                            break;
                        case "chatReset":
                            // Cambio de KB/environment con el panel ya abierto (ver gxResetChat() en
                            // IeChatHtmlBuilder) — vuelve al gate hasta el próximo "Iniciar chat".
                            _chatStartedForAgents = false;
                            break;
                        case "getModel":
                            EnsureSettings();
                            panel.SendToJs(new { type = "response", id, json = JsonConvert.SerializeObject(_model ?? "") });
                            break;
                        case "getServeAuth":
                            panel.SendToJs(new { type = "response", id, json = "{\"password\":\"\"}" });
                            break;
                        case "openExternalUrl":
                            // El control WebBrowser (IE embebido) no tiene ventana propia para abrir un
                            // link con target='_blank' — el click no hacía nada (bug real, reportado con
                            // el aviso de actualización de GitHub). Se abre aquí con el navegador real del
                            // sistema. Solo http/https — nunca un esquema arbitrario que Process.Start
                            // pudiera interpretar como ejecutable u otra acción del sistema.
                            var extUrl = (string)prms?["url"];
                            if (!string.IsNullOrWhiteSpace(extUrl)
                                && Uri.TryCreate(extUrl, UriKind.Absolute, out var extUri)
                                && (extUri.Scheme == Uri.UriSchemeHttp || extUri.Scheme == Uri.UriSchemeHttps))
                            {
                                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(extUri.AbsoluteUri) { UseShellExecute = true }); }
                                catch (Exception ex) { Log.Warn("[GxBrain] openExternalUrl('" + extUrl + "'): " + ex.Message); }
                            }
                            else
                            {
                                Log.Warn("[GxBrain] openExternalUrl: URL inválida o esquema no permitido: '" + extUrl + "'.");
                            }
                            break;
                    }
                }
                catch (Exception ex) { Log.Warn("[GxBrain] IePanel message: " + ex.Message); }
            };
            panel.OnPanelReady = () =>
            {
                Log.Info("[GxBrain] IePanel OnPanelReady _contextReady=" + _contextReady + " _summary=" + !string.IsNullOrEmpty(_summary));
                PushLoginState();
                // Sin sesión: ni modelos, ni ajustes, ni historial, ni contexto (ResumeSessionWork vuelve a llamar aquí).
                if (!IsSessionAllowed()) return;
                EnsureSettings();
                try
                {
                    SendInitModels(panel, false);
                }
                catch (Exception ex) { Log.Warn("[GxBrain] IeModels: " + ex.Message); }
                panel.SendToJs(new { type = "initSettings", settings = BuildSettingsJson() });
                SendStatsToIe();
                if (!string.IsNullOrEmpty(_model))
                    panel.SendToJs(new { type = "setModel", model = _model });
                try
                {
                    // Log detallado (bug real reportado 2026-07-16: reabrir GeneXus después de
                    // generar un reporte cargaba el chat vacío, sin evidencia de POR QUÉ en el log
                    // — no había ninguna línea que dijera si esto se ejecutó, si encontró
                    // entradas, o si el JSON armado vino vacío). Con esto, la próxima vez que pase
                    // el log dice exactamente en qué paso se perdió el historial.
                    if (_memory == null)
                    {
                        Log.Warn("[GxBrain] IeHistory: _memory es null — no hay conexión a BD, no se puede restaurar historial.");
                    }
                    else if (string.IsNullOrEmpty(_chatSessionId))
                    {
                        Log.Warn("[GxBrain] IeHistory: _chatSessionId vacío en OnPanelReady — no se puede restaurar historial.");
                    }
                    else
                    {
                        var entries = _memory.GetRecentHistory(_chatSessionId, 20)?.ToList();
                        Log.Info($"[GxBrain] IeHistory: kb={_session.KbPath} env={_session.EnvironmentPath} sesión={_chatSessionId} GetRecentHistory devolvió {entries?.Count ?? 0} entrada(s).");
                        var histJson = BuildHistoryJson(entries);
                        if (!string.IsNullOrEmpty(histJson))
                        {
                            panel.SendToJs(new { type = "initHistory", history = histJson });
                            _historySentToIe = true;
                            Log.Info($"[GxBrain] IeHistory: initHistory enviado ({histJson.Length} chars).");
                        }
                        else
                        {
                            Log.Warn("[GxBrain] IeHistory: BuildHistoryJson devolvió vacío/null — no se envía initHistory.");
                        }
                    }
                }
                catch (Exception ex) { Log.Warn("[GxBrain] IeHistory: " + ex.Message); }
                if (_contextReady)
                {
                    panel.SendToJs(new { type = "contextProgress", detail = _lastDetail ?? Msg.ContextReady(_language), done = true });
                    if (!string.IsNullOrEmpty(_summary))
                        panel.SendToJs(new { type = "firstMessage", text = _summary });
                }
                else
                {
                    EnsureContextBuildStarted();
                    if (_contextReady)
                    {
                        panel.SendToJs(new { type = "contextProgress", detail = _lastDetail ?? Msg.ContextReady(_language), done = true });
                        if (!string.IsNullOrEmpty(_summary))
                            panel.SendToJs(new { type = "firstMessage", text = _summary });
                    }
                }
            };
            if (panel.IsReady)
            {
                Log.Info("[GxBrain] WireIePanel: panel ya listo, invocando OnPanelReady.");
                panel.FlushPending();
                panel.OnPanelReady?.Invoke();
            }
        }

        // ── Generación del contexto de la KB ──────────────────────────────────

        private void EnsureContextBuildStarted()
        {
            if (_ctxStarted) return;
            _ctxStarted = true;

            var ui = GxBrainPackage.UiSyncContext;
            var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));

            // Watchdog: si el build excede el timeout, forzar estado listo con error.
            // El registro se cancela automáticamente cuando timeoutCts se dispose en el finally.
            timeoutCts.Token.Register(() =>
            {
                Log.Warn("[GxBrain] Context build cancelado por timeout (5 min).");
                _contextReady = true;
                PostProgress(Msg.ContextCancelledTimeout(_language), true);
            });

            Task.Run(() =>
            {
                try
                {
                    var baseDir = !string.IsNullOrEmpty(_session.EnvironmentPath)
                        ? _session.EnvironmentPath
                        : Path.GetTempPath();
                    // Convención del proyecto (igual que los designs en DesignPaths): {environment}/web/GxBrain/...
                    var ctxDir = Path.Combine(baseDir, "web", "GxBrain", "context");

                    var store   = new ContextStore(ctxDir);
                    var reader  = new UiKbReader(new KbReader(), ui);   // lee la KB en el hilo de UI
                    var content = new UiObjectContentReader(new KbObjectContentReader(), ui); // contenido del objeto en foco
                    var knowledgePath = ComputeKnowledgePath();
                    // Conocimiento custom del usuario: {environment}/web/GxBrain/rag|skill/<tipo>_<contexto>.md,
                    // se suma al rag/skill base del plugin (ver KnowledgeLoader.LoadCustomKnowledge).
                    var customKnowledgePath = Path.Combine(baseDir, "web", "GxBrain");
                    var patternReader = new UiPatternInfoReader(new KbPatternInfoReader(), ui);
                    _ctxSvc = new ContextService(reader, store, this, content, knowledgePath, customKnowledgePath, patternReader); // 'this' = IContextProgress
                    _ctxSvc.PlatformDescriber = GxBrain.Nexus.Tools.Context.PlatformContext.DescribeCurrentKb; // plataforma de la KB para "panel"

                    var result = _ctxSvc.Build(_language);
                    _summary = BuildSummary(result, _language);
                    _contextReady = true;
                    _iePanel?.SendToJs(new { type = "contextProgress", detail = Msg.ContextReady(_language), done = true });
                    PostFirst(_summary);
                    PushHistoryToActive();   // front ya cargado → el historial llega y queda listo para "Iniciar"
                    StartRefreshTimer();
                    var gxBrainDir = Path.Combine(baseDir, "web", "GxBrain");
                    StartHttpServer(gxBrainDir);
                    // Re-escribir el rol del agente ahora que el resumen de la KB existe
                    // (si el guard de StartHttpServer ya había corrido sin summary).
                    WriteAgentInstructions(gxBrainDir);
                    Log.Info("[GxBrain] Contexto generado.");
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] Error generando contexto.", ex);
                    _contextReady = true; // no bloquear el chat para siempre si falla
                    PostProgress("No se pudo generar el contexto: " + ex.Message, true);
                }
                finally
                {
                    timeoutCts.Dispose();
                }
            });
        }

        // Envía el historial de la sesión persistente al panel activo. El front lo guarda y lo pinta
        // recién al apretar "Iniciar" — no oculta el welcome ni pinta solo.
        private void PushHistoryToActive()
        {
            if (_historySentToIe || !IsSessionAllowed()) return;
            if (_memory == null || string.IsNullOrEmpty(_chatSessionId))
            {
                Log.Warn($"[GxBrain] PushHistory: _memory={(_memory!=null?"ok":"null")} _chatSessionId={(_chatSessionId??"null")} kb={_session.KbPath} env={_session.EnvironmentPath} — no se puede enviar historial.");
                return;
            }
            string json;
            try { json = BuildHistoryJson(_memory.GetRecentHistory(_chatSessionId, 20)); }
            catch (Exception ex) { Log.Warn("[GxBrain] PushHistory build: " + ex.Message); return; }
            if (string.IsNullOrEmpty(json)) return;
            _historySentToIe = true;
            _iePanel?.SendToJs(new { type = "initHistory", history = json });
        }

        // IContextProgress: ContextService reporta progreso por aquí.
        public void Report(ContextProgressEvent ev) => PostProgress(ev?.Detail ?? "", ev != null && ev.Done);

        private void PostProgress(string detail, bool done)
        {
            _lastDetail = detail;
            if (done) _contextReady = true;
            _iePanel?.SendToJs(new { type = "contextProgress", detail, done });
        }

        private void PostFirst(string markdown)
        {
            _iePanel?.SendToJs(new { type = "firstMessage", text = markdown });
        }

        // header opcional: sin un título claro por mensaje, las tarjetas de fase se mezclan en el chat
        // y es fácil perderse dónde terminó una fase y empezó la siguiente — sobre todo con varias
        // fases seguidas, todas con forma de tarjeta y sin nada que las separe visualmente.
        // footer opcional: el llamador decide el texto según lo que YA sabe que va a pasar (avanza sola,
        // reintenta, o aborta pidiendo respuesta) — antes se adivinaba aquí mismo con un texto fijo
        // ("no hace falta que respondas") apenas viendo que no había acciones, sin saber el desenlace
        // real; eso hizo que el aviso quedara mostrando "no hace falta que respondas" un instante antes
        // de que el plan abortara pidiéndole al usuario que elija cómo seguir (bug real, reportado).
        private void PostPhaseResult(string panelJson, string header = null, string footer = null)
        {
            if (!string.IsNullOrEmpty(header) || !string.IsNullOrEmpty(footer))
            {
                try
                {
                    var jo = JObject.Parse(panelJson);
                    var expl = (string)jo["explanation"] ?? "";
                    if (!string.IsNullOrEmpty(footer))
                        expl += "<br><br><i>(" + footer + ")</i>";
                    jo["explanation"] = (header ?? "") + expl;
                    panelJson = jo.ToString(Formatting.None);
                }
                catch (Exception ex) { Log.Warn("[GxBrain] PostPhaseResult: no se pudo agregar header/footer. " + ex.Message); }
            }
            _iePanel?.SendToJs(new { type = "phaseMessage", json = panelJson });
        }

        // Aviso de "pensando" para la ejecución de una fase: a diferencia de sendPrompt (que muestra
        // el indicador desde el JS antes de llamar), ExecuteNextPhase corre en background sin que el
        // usuario haya tocado nada — sin este push, no hay forma de saber que algo está corriendo.
        private void PostPhaseThinking(int number, int total, string description)
        {
            _iePanel?.SendToJs(new { type = "phaseThinking", number, total, text = description });
        }

        // Empuje de progreso EN VIVO durante los ciclos de corrección de Sentinel — antes el usuario
        // veía "Fase X/Y: <descripción>" clavado en pantalla durante toda la corrección (que puede
        // tardar minutos, varios ciclos, reintentos por timeout) sin ninguna señal de que seguía vivo.
        // No toca #progTrack (la barra de fases) — solo actualiza el texto del bubble de "pensando",
        // funciona igual dentro de una fase o en un sendPrompt normal.
        private void PostSentinelProgress(string text)
        {
            _iePanel?.SendToJs(new { type = "sentinelProgress", text });
        }

        // Agrupa las acciones ejecutadas por objeto y genera un resumen legible en markdown.
        // Ej: "- Transaction:Cliente → Modificadas Parts: Rules, Events. Evento 'Start' agregado."
        private string BuildInterventionSummaryMarkdown(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return null;

            var groups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<ToolCallEntry>>();
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                var name = ActionTarget.NameOf(a) ?? "";
                var type = ActionTarget.TypeOf(a) ?? "";
                var key = name + "|" + type;
                if (!groups.ContainsKey(key))
                    groups[key] = new System.Collections.Generic.List<ToolCallEntry>();
                groups[key].Add(a);
            }

            if (groups.Count == 0) return null;

            var lines = new System.Collections.Generic.List<string> { "**Objetos intervenidos:**" };

            foreach (var kv in groups)
            {
                var parts = kv.Value;
                var name  = kv.Key.Split('|')[0];
                var type  = kv.Key.Split('|')[1];
                var header = string.IsNullOrEmpty(type) ? name : type + ":" + name;
                var bullets = new System.Collections.Generic.List<string>();

                // Acción principal (CRUD)
                foreach (var a in parts)
                {
                    var tool = a.Tool;
                    if (tool == "create_object") { bullets.Add("Creado"); break; }
                    if (tool == "delete_object") { bullets.Add("Eliminado"); break; }
                    if (tool == "rename_object")
                    {
                        var nn = a.Parameters.TryGetValue("newObjectName", out var nno) ? nno?.ToString() : "?";
                        bullets.Add("Renombrado a " + nn); break;
                    }
                    if (tool == "move_object_to_folder")
                    {
                        var tf = a.Parameters.TryGetValue("targetFolder", out var tfo) ? tfo?.ToString() : "?";
                        bullets.Add("Movido a " + tf); break;
                    }
                }

                // Modificaciones específicas
                foreach (var a in parts)
                {
                    var tool = a.Tool;
                    if (tool == "create_object" || tool == "delete_object" || tool == "rename_object" || tool == "move_object_to_folder")
                        continue;

                    if (tool == "set_part_content")
                    {
                        var pn = a.Parameters.TryGetValue("partName", out var pno) ? pno?.ToString() : null;
                        if (string.IsNullOrEmpty(pn)) continue;
                        var prefix = "Modificadas Parts:";
                        var idx = bullets.FindIndex(b => b.StartsWith(prefix));
                        if (idx < 0) bullets.Add(prefix + " " + pn);
                        else if (!bullets[idx].Contains(pn)) bullets[idx] += ", " + pn;
                    }
                    else if (tool == "add_event")
                    {
                        var en = a.Parameters.TryGetValue("eventName", out var eno) ? eno?.ToString() : "?";
                        bullets.Add("Evento '" + en + "' agregado");
                    }
                    else if (tool == "add_variable")
                    {
                        var vn = a.Parameters.TryGetValue("variableName", out var vno) ? vno?.ToString() : "?";
                        bullets.Add("Variable &" + vn + " agregada");
                    }
                    else if (tool == "remove_variable")
                    {
                        var vn = a.Parameters.TryGetValue("variableName", out var vno) ? vno?.ToString() : "?";
                        bullets.Add("Variable &" + vn + " eliminada");
                    }
                    else if (tool == "update_variable")
                    {
                        var vn = a.Parameters.TryGetValue("variableName", out var vno) ? vno?.ToString() : "?";
                        bullets.Add("Variable &" + vn + " modificada");
                    }
                    else if (tool == "add_rule")
                    {
                        var rl = a.Parameters.TryGetValue("rule", out var rlo) ? rlo?.ToString() : "?";
                        var shortRule = rl.Length > 60 ? rl.Substring(0, 57) + "..." : rl;
                        bullets.Add("Regla '" + shortRule + "' agregada");
                    }
                    else if (tool == "add_sdt_variable" || tool == "add_sdt_item")
                    {
                        var vn = a.Parameters.TryGetValue("variableName", out var vno) ? vno?.ToString() : null;
                        var si = a.Parameters.TryGetValue("sdtItemName", out var sio) ? sio?.ToString() : null;
                        var label = vn ?? si ?? "?";
                        bullets.Add((tool == "add_sdt_variable" ? "Variable SDT &" : "Item SDT ") + label + " agregado");
                    }
                    else if (tool == "add_transaction_attribute")
                    {
                        var at = a.Parameters.TryGetValue("attributeName", out var ato) ? ato?.ToString() : "?";
                        var auto = a.Parameters.TryGetValue("autonumber", out var au)
                            && string.Equals(au?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
                        bullets.Add("Atributo " + at + " agregado" + (auto ? " (autonumérico)" : ""));
                    }
                    else if (tool == "add_transaction_level")
                    {
                        var ln = a.Parameters.TryGetValue("levelName", out var lno) ? lno?.ToString() : "?";
                        bullets.Add("Nivel " + ln + " agregado");
                    }
                    else if (tool == "table_manage_index")
                    {
                        var ix = a.Parameters.TryGetValue("indexName", out var ixo) ? ixo?.ToString() : "?";
                        bullets.Add("Índice " + ix + " gestionado");
                    }
                    else if (tool == "update_object_property")
                    {
                        var pn = a.Parameters.TryGetValue("propertyName", out var pno) ? pno?.ToString() : "?";
                        bullets.Add("Propiedad " + GxBrain.Core.Guided.GuidedPropertyNames.Display(pn) + " actualizada");
                    }
                    else if (tool == "set_webform_content")
                    {
                        bullets.Add("WebForm actualizado");
                    }
                    else if (tool == "set_usercontrol_source")
                    {
                        bullets.Add("UserControl actualizado");
                    }
                    else if (tool == "add_menu_option")
                    {
                        bullets.Add("Opción de menú agregada");
                    }
                    else if (tool == "add_external_method")
                    {
                        bullets.Add("Método externo agregado");
                    }
                    else if (tool == "add_theme_style" || tool == "add_theme_color")
                    {
                        bullets.Add("Tema actualizado");
                    }
                    else if (tool == "add_dataselector_condition")
                    {
                        bullets.Add("Condición DataSelector agregada");
                    }
                    else
                    {
                        var ds = DescribeActionFriendly(a);
                        if (!string.IsNullOrEmpty(ds))
                            bullets.Add(ds);
                    }
                }

                if (bullets.Count == 0) bullets.Add("Modificado");
                lines.Add("- " + header + " → " + string.Join(". ", bullets));
            }

            return string.Join("\n", lines);
        }

        private void PostActionSummary(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var md = BuildInterventionSummaryMarkdown(actions);
            if (!string.IsNullOrEmpty(md))
                _iePanel?.SendToJs(new { type = "actionSummary", text = md });
        }

        private void StartRefreshTimer()
        {
            try
            {
                long ms = (long)Math.Max(1, _refreshHours) * 3600 * 1000;
                _ctxTimer = new Timer(_ => SafeRefresh(), null, ms, ms);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] StartRefreshTimer: " + ex.Message); }
        }

        private void SafeRefresh()
        {
            try
            {
                var diff = _ctxSvc?.Refresh(_language);
                if (diff != null && diff.HasChanges)
                    PostProgress(Msg.AutoRefreshContextUpdated(_language, diff.Added.Count, diff.Removed.Count, diff.Modified.Count), true);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] Refresh: " + ex.Message); }
        }
    }
}
