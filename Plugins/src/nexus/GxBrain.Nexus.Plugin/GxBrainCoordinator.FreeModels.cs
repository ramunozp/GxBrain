using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Nexus.Plugin.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    // Filtro de modelos gratis que no responden: chequeo en segundo plano tras arrancar el motor y
    // filtrado de la lista que ve el panel. Ver Models\FreeModelHealthChecker.
    public partial class GxBrainCoordinator
    {
        private FreeModelHealthChecker _freeChecker;
        private volatile bool _freeCheckRunning;
        private CancellationTokenSource _freeCheckCts;

        private void StartFreeModelCheck()
        {
            try
            {
                var client = _llmClient;
                if (client == null || _freeChecker != null) return;
                _freeChecker = new FreeModelHealthChecker(client, new FreeModelHealthCache());
                var cts = _freeCheckCts = new CancellationTokenSource();
                var checker = _freeChecker;
                // El chequeo es libre del login: el cierre de sesión no le mata el serve mientras corre.
                _freeCheckRunning = true;
                Task.Run(() =>
                {
                    try
                    {
                        // Pequeña espera para no competir con el arranque del IDE / primer prompt.
                        if (cts.Token.WaitHandle.WaitOne(8000)) return;
                        checker.Run(cts.Token);
                        if (!cts.IsCancellationRequested) PushModelsToPanel();
                    }
                    catch (OperationCanceledException) { Log.Info("[GxBrain] Chequeo de modelos gratis cancelado."); }
                    catch (Exception ex) { Log.Warn("[GxBrain] Chequeo de modelos gratis falló: " + ex.Message); }
                    finally
                    {
                        _freeCheckRunning = false;
                        if (!IsSessionAllowed())
                        {
                            try { _serveRunner?.Stop(); }
                            catch (Exception ex) { Log.Warn("[GxBrain] No se pudo detener el serve tras el chequeo de modelos: " + ex.Message); }
                        }
                    }
                });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] StartFreeModelCheck: " + ex.Message); }
        }

        private void StopFreeModelCheck()
        {
            try { _freeCheckCts?.Cancel(); _freeCheckCts?.Dispose(); _freeCheckCts = null; _freeChecker = null; }
            catch (Exception ex) { Log.Warn("[GxBrain] StopFreeModelCheck: " + ex.Message); }
        }

        /// <summary>Llamar desde el catch de un prompt (chat / thinking-phrases) con el modelo usado.
        /// Si es gratis y el fallo es de auth/clave/404/inexistente, lo oculta al instante y refresca el panel.</summary>
        private void ReportModelFailure(string model, Exception ex)
        {
            try
            {
                var checker = _freeChecker;
                if (checker == null || ex == null || !FreeModelHealthChecker.IsFreeId(model)) return;
                var msg = ex.Message ?? "";
                if (FreeModelHealthChecker.IsServeAuthError(msg))
                {
                    Log.Warn($"[GxBrain] Fallo de autenticación del serve opencode (401) con el modelo '{model}': no se marca el modelo como no saludable. {msg}");
                    return;
                }
                if (!FreeModelHealthChecker.IsFatalModelError(msg)) return;
                if (checker.MarkUnhealthy(model, msg))
                    Task.Run(() => PushModelsToPanel());
            }
            catch (Exception e) { Log.Warn("[GxBrain] ReportModelFailure: " + e.Message); }
        }

        private void PushModelsToPanel()
        {
            try { if (IsSessionAllowed()) SendInitModels(_iePanel, false); }
            catch (Exception ex) { Log.Warn("[GxBrain] PushModelsToPanel: " + ex.Message); }
        }

        /// <summary>Envía initModels al panel con la lista ya filtrada ({models,error,hidden}).</summary>
        private void SendInitModels(GxBrain.Nexus.Panel.GxBrainIePanel panel, bool force)
        {
            if (panel == null) return;
            var mr = JObject.Parse(GetModelsResultJson(force));
            var sw = SwitchAwayFromUnhealthyModel();
            panel.SendToJs(new { type = "initModels", models = mr["models"], error = (string)mr["error"], hidden = (int?)mr["hidden"] ?? 0 });
            if (sw != null)
            {
                panel.SendToJs(new { type = "setModel", model = sw.Item2 });
                panel.SendToJs(new { type = "modelNotice", text = $"El modelo {sw.Item1} no responde ({sw.Item3}); se cambió a {sw.Item2}." });
            }
        }

        // Si el modelo del chat quedó oculto (no responde), lo cambia a otro que funcione y lo persiste igual
        // que el setModel del panel. Devuelve (anterior, nuevo, motivo) o null si no hubo cambio.
        private Tuple<string, string, string> SwitchAwayFromUnhealthyModel()
        {
            try
            {
                var checker = _freeChecker;
                var current = _model;
                if (checker == null || string.IsNullOrWhiteSpace(current)) return null;
                lock (_modelsLock)
                {
                    var hiddenIds = checker.GetHiddenIds();
                    if (!hiddenIds.Contains(current)) return null;

                    var ids = new List<string>();
                    if (!string.IsNullOrEmpty(_modelsResultJson))
                        foreach (var m in (JObject.Parse(_modelsResultJson)["models"] as JArray) ?? new JArray())
                            ids.Add((string)m["id"]);
                    var next = ModelReplacementPicker.Pick(current, ids, hiddenIds);
                    var reason = checker.GetFailureReason(current);
                    reason = string.IsNullOrWhiteSpace(reason) ? "sin motivo registrado" : (reason.Length > 140 ? reason.Substring(0, 140) + "…" : reason);
                    if (string.IsNullOrEmpty(next))
                    {
                        Log.Warn($"[GxBrain] El modelo '{current}' no responde ({reason}) y no hay otro disponible para reemplazarlo.");
                        return null;
                    }
                    EnsureSettings();
                    Log.Info($"[GxBrain] ChatModel cambiado automáticamente (no responde: {reason}): '{current}' → '{next}'.");
                    _model = next;
                    if (_gxSettings != null)
                    {
                        _gxSettings.ChatModel = next;
                        _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings);
                    }
                    LoadStatsForModel(next);
                    SendStatsToIe();
                    return Tuple.Create(current, next, reason);
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SwitchAwayFromUnhealthyModel: " + ex.Message); return null; }
        }

        // Quita de la lista todos los gratis con fallo vigente (incluido el seleccionado: antes se dejaba con
        // noResponde=true; ahora SwitchAwayFromUnhealthyModel cambia el modelo del chat).
        private string ApplyFreeFilter(string resultJson)
        {
            var checker = _freeChecker;
            if (checker == null || string.IsNullOrEmpty(resultJson)) return resultJson;
            try
            {
                var hiddenIds = checker.GetHiddenIds();
                if (hiddenIds.Count == 0) return resultJson;
                var obj = JObject.Parse(resultJson);
                var models = obj["models"] as JArray;
                if (models == null) return resultJson;
                var kept = new JArray();
                int hidden = 0;
                foreach (var m in models)
                {
                    var id = (string)m["id"];
                    if (id != null && hiddenIds.Contains(id))
                    {
                        hidden++;
                        continue;
                    }
                    kept.Add(m);
                }
                obj["models"] = kept;
                obj["hidden"] = hidden;
                return obj.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] ApplyFreeFilter: " + ex.Message); return resultJson; }
        }
    }
}
