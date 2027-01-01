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
using GxBrain.Nexus.Plugin.Mcp.Execution;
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

        // ── Settings del Chat ─────────────────────────────────────────────────

        private string GxBrainDir()
        {
            if (_gxBrainDirCache != null) return _gxBrainDirCache;
            var baseDir = !string.IsNullOrEmpty(_session.EnvironmentPath)
                ? _session.EnvironmentPath
                : (!string.IsNullOrEmpty(_session.KbPath) ? _session.KbPath : Path.GetTempPath());
            _gxBrainDirCache = Path.Combine(baseDir, "web", "GxBrain");
            return _gxBrainDirCache;
        }

        // Carga las preferencias persistidas (BD) una vez y las refleja en los campos en memoria.
        private void EnsureSettings()
        {
            if (_settingsSvc != null) return;
            var connStr = _session.ConnectionString;
            _settingsSvc = new SettingsRepository(connStr ?? string.Empty);

            // Historial + caché + papelera de reciclaje (misma BD). Antes _recycleBin nunca se
            // instanciaba en ningún composition root real → ToolRegistry recibía siempre null,
            // las 3 tools de papelera no se registraban y delete_object borraba sin pasar por
            // gb.GxBrain_RecycleBin (bug real, no un caso raro de DB caída). Ver ToolRegistry.cs.
            if (!string.IsNullOrWhiteSpace(connStr))
            {
                if (_memory == null) _memory = new MemoryRepository(connStr);
                if (_cache  == null) _cache  = new CacheRepository(connStr);
                if (_recycleBin == null) _recycleBin = new RecycleBinRepository(connStr);
            }
            // Lo que escribe en la BD o lista modelos exige sesión de GitHub (ver InitializeSessionData).
            EnsureSchemaIfAllowed();

            _gxSettings  = _settingsSvc.LoadWithEnv(_session.KbPath, _session.EnvironmentPath);
            if (!string.IsNullOrWhiteSpace(_gxSettings.ChatModel)) _model = _gxSettings.ChatModel;
            _agentModel = _gxSettings.AgentModel ?? string.Empty;
            InitializeSessionData();
            _reasoningEffort = string.IsNullOrWhiteSpace(_gxSettings.ReasoningEffort) ? "medium" : _gxSettings.ReasoningEffort;
            _toneId     = string.IsNullOrWhiteSpace(_gxSettings.Tone) ? "default" : _gxSettings.Tone;
            _language   = string.IsNullOrWhiteSpace(_gxSettings.Language) ? "es" : _gxSettings.Language;
            InitReadOnlyFromSettings();
            NLogConfigurator.SetEnabled(_gxSettings.EnableLogging);
            _tone       = ResolveToneText(_toneId, _language);
            // Sin truncar y en una sola línea propia — pedido explícito del usuario (2026-07-19): el
            // JSON completo de settings que viaja a initSettings/initSettings queda cortado en el log de
            // JS (gxOnMsg:str[...]), así que ChatModel/AgentModel reales nunca se veían enteros ahí.
            // Esta línea es la fuente de verdad de qué modelo usa cada tipo de llamada al arrancar/
            // recargar settings.
            Log.Info($"[GxBrain] Settings cargados: ChatModel='{_model}' AgentModel='{_agentModel}' ReasoningEffort='{_reasoningEffort}'.");
        }

        private void EnsureSchemaIfAllowed()
        {
            var connStr = _session.ConnectionString;
            if (!IsSessionAllowed() || string.IsNullOrWhiteSpace(connStr)) return;
            // El schema (incl. GxBrain_Settings) se crea al arrancar el coordinator o al iniciar sesión (idempotente).
            try { DatabaseInitializer.EnsureSchema(connStr); }
            catch (Exception ex) { Log.Warn("[GxBrain] EnsureSchema: " + ex.Message); }
        }

        // Datos que requieren sesión: esquema, sesión de historial y modelos por defecto. Idempotente.
        private void InitializeSessionData()
        {
            if (!IsSessionAllowed() || _settingsSvc == null || _gxSettings == null) return;
            EnsureSchemaIfAllowed();
            if (_memory != null && string.IsNullOrEmpty(_chatSessionId))
            {
                try { _chatSessionId = _memory.GetOrCreateSessionWithEnv(_session.KbPath, _session.EnvironmentPath); }
                catch (Exception ex) { Log.Warn("[GxBrain] GetOrCreateSession: " + ex.Message); _chatSessionId = _session.SessionId; }
            }
            // Auto-select first free model if no model configured for this KB/environment
            if (string.IsNullOrWhiteSpace(_model))
            {
                var freeModel = GetFirstFreeModel();
                if (!string.IsNullOrWhiteSpace(freeModel))
                {
                    _model = freeModel;
                    _gxSettings.ChatModel = freeModel;
                    _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings);
                    Log.Info($"[GxBrain] Auto-seleccionado modelo free por defecto: {freeModel}");
                }
            }
            if (string.IsNullOrWhiteSpace(_agentModel))
            {
                _agentModel = GetFirstFlashModel() ?? _model;
                _gxSettings.AgentModel = _agentModel;
                _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings);
            }
        }

        // Normaliza a "es"/"en"/"pt" — mismo criterio que langKey() del lado JS.
        private static string langKeyFor(string language)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return "en";
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase)) return "pt";
            return "es";
        }

        // "en" → inglés, "pt" → portugués, cualquier otro valor → español (incluye "auto", valor
        // legado de cuando existía esa opción — nunca hizo detección real, así que se quitó del
        // selector y el default explícito pasó a ser español).
        private static string SystemPromptFor(ToneDefinition def, string language)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return def.SystemPromptEn;
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase)) return def.SystemPromptPt;
            return def.SystemPromptEs;
        }

        private static Dictionary<string, string> UiFor(ToneDefinition def, string language)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return def.UIen;
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase)) return def.UIpt;
            return def.UIes;
        }

        private static string ResolveToneText(string toneId, string language)
        {
            var def = ToneLibrary.Get(toneId);
            return SystemPromptFor(def, language);
        }

        private void EnsureThinkingPhrases(string toneId)
        {
            var def = ToneLibrary.Get(toneId);
            if (def.ThinkingPhrases.Count > 0) return;
            var ui = UiFor(def, _language);
            var fallback = ui != null && ui.ContainsKey("thinking") ? ui["thinking"] : "...";
            // El caché es por TONO + IDIOMA — sin el idioma en la clave, cambiar de idioma seguía
            // trayendo las frases ya generadas en el idioma anterior (mismo tono, misma clave vieja).
            var cacheKey = "thinking:" + toneId + ":" + langKeyFor(_language);

            string json = null;
            if (_settingsSvc != null)
            {
                try { json = _settingsSvc.ReadGlobalStat(cacheKey); }
                catch (Exception ex) { Log.Warn("[GxBrain] ReadThinkingPhrases: " + ex.Message); }
            }

            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var arr = JsonConvert.DeserializeObject<List<string>>(json);
                    if (arr != null && arr.Count > 0) { def.ThinkingPhrases = arr; return; }
                }
                catch (Exception ex) { Log.Warn("[GxBrain] ReadThinkingPhrases: JSON de frases corrupto en BD: " + ex.Message); }
            }

            def.ThinkingPhrases = def.ThinkingFallbacks.Count > 0
                ? new List<string>(def.ThinkingFallbacks)
                : new List<string> { fallback };

            if (_llmClient != null && !string.IsNullOrWhiteSpace(_model) && IsSessionAllowed())
            {
                var captureToneId = toneId;
                var captureDef = def;
                var captureLanguage = _language;
                Task.Run(() =>
                {
                    try
                    {
                        string prompt;
                        if (string.Equals(captureLanguage, "en", StringComparison.OrdinalIgnoreCase))
                            prompt = "Generate 20 short thinking phrases (max 50 characters each) for this character. The phrases should be what the character might think or say while processing a user's question. Return ONLY a raw JSON array of strings.\n\nCharacter: " + captureDef.SystemPromptEn;
                        else if (string.Equals(captureLanguage, "pt", StringComparison.OrdinalIgnoreCase))
                            prompt = "Gere 20 frases curtas de pensamento (m\u00e1x. 50 caracteres cada) para este personagem. As frases devem ser o que o personagem pensaria ou diria enquanto processa a pergunta de um usu\u00e1rio. Retorne APENAS um array JSON de strings.\n\nPersonagem: " + captureDef.SystemPromptPt;
                        else
                            prompt = "Gener\u00e1 20 frases de pensamiento cortas (m\u00e1x 50 caracteres cada una) para este personaje. Las frases deben ser lo que el personaje podr\u00eda pensar o decir mientras procesa la pregunta de un usuario. Devolv\u00e9 SOLO un array JSON de strings.\n\nPersonaje: " + captureDef.SystemPromptEs;

                        var opts = new LlmRunOptions
                        {
                            // Sesión propia y de un solo uso: compartir la del chat dejaba este pedido
                            // dentro de la conversación del usuario y el modelo lo contestaba en el
                            // siguiente mensaje (la lista de frases aparecía como respuesta del chat).
                            SessionId = (_chatSessionId ?? _session.SessionId) + "::thinking-phrases::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                            AgentType = null,
                            Model = _model,
                            Purpose = "thinking-phrases",
                            // Por-llamada (no mutando _llmClient.TimeoutSeconds compartido — ver
                            // comentario en LlmRunOptions.TimeoutSeconds): generación chica en background,
                            // no debe contaminar el timeout de otra llamada corriendo en paralelo.
                            TimeoutSeconds = 15,
                        };
                        var resp = _llmClient.Run(opts, prompt);
                        if (resp != null && !string.IsNullOrWhiteSpace(resp.Explanation))
                        {
                            var arr = JsonConvert.DeserializeObject<List<string>>(resp.Explanation);
                            if (arr != null && arr.Count > 0)
                            {
                                captureDef.ThinkingPhrases = arr;
                                if (_settingsSvc != null)
                                {
                                    try { _settingsSvc.SaveGlobalStat(cacheKey, JsonConvert.SerializeObject(arr)); }
                                    catch (Exception ex) { Log.Warn("[GxBrain] SaveThinkingPhrases: " + ex.Message); }
                                }
                            }
                        }
                    }
                    catch (Exception ex) { ReportModelFailure(_model, ex); Log.Warn("[GxBrain] LLM thinking phrases fall\u00f3: " + ex.Message); }
                });
            }
        }

        private string PickThinkingPhrase()
        {
            var def = ToneLibrary.Get(_toneId);
            if (def.ThinkingPhrases.Count == 0) EnsureThinkingPhrases(_toneId);
            if (def.ThinkingPhrases.Count == 0)
            {
                var ui = UiFor(def, _language);
                return ui != null && ui.ContainsKey("thinking") ? ui["thinking"] : "...";
            }
            var idx = _thinkingRand.Next(def.ThinkingPhrases.Count);
            var phrase = def.ThinkingPhrases[idx];
            def.ThinkingPhrases.RemoveAt(idx);
            return phrase;
        }

        // Resultado de `opencode models` reutilizado entre init/OnPanelReady/banner/panel (una sola ejecución
        // por coordinador; se refresca solo con force=true o si la lista anterior vino vacía).
        private string _modelsResultJson = null;   // GX16: nunca se asigna (no se listan modelos)
        private readonly object _modelsLock = new object();

        /// <summary>{"models":[...],"error":"..."} cacheado.</summary>
        internal string GetModelsResultJson(bool force)
        {
#if GX16
            // GX16: sin motor LLM interno, no hay modelos que elegir ni se ejecuta opencode.
            return "{\"models\":[],\"error\":\"\",\"hidden\":0}";
#else
            // Sin sesión no se lanza opencode para listar modelos (y no se cachea la lista vacía).
            if (!IsSessionAllowed()) return "{\"models\":[],\"error\":\"\",\"hidden\":0}";
            lock (_modelsLock)
            {
                if (force || _modelsResultJson == null || _modelsResultJson.StartsWith("{\"models\":[],"))
                    _modelsResultJson = GxBrainHostObject.GetAvailableModelsResult(GxBrainDir());
                return ApplyFreeFilter(_modelsResultJson);
            }
#endif
        }

        internal string GetModelsArrayJson(bool force)
        {
            try { return GetModelsResultJson(force) is string r ? JObject.Parse(r)["models"].ToString(Formatting.None) : "[]"; }
            catch (Exception ex) { Log.Warn("[GxBrain] GetModelsArrayJson: " + ex.Message); return "[]"; }
        }

        private string GetFirstFreeModel()
        {
            try
            {
                var modelsJson = GetModelsArrayJson(false);
                if (!string.IsNullOrEmpty(modelsJson) && modelsJson != "[]")
                {
                    var modelsArray = JArray.Parse(modelsJson);
                    foreach (var modelObj in modelsArray)
                    {
                        var modelId = (string)modelObj["id"];
                        if (!string.IsNullOrWhiteSpace(modelId) &&
                            (modelId.Contains("free") || modelId.StartsWith("opencode")))
                        {
                            return modelId;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBanner] GetFirstFreeModel error: " + ex.Message);
            }
            return null;
        }

        private string GetFirstFlashModel()
        {
            try
            {
                var modelsJson = GetModelsArrayJson(false);
                if (!string.IsNullOrEmpty(modelsJson) && modelsJson != "[]")
                {
                    var modelsArray = JArray.Parse(modelsJson);
                    foreach (var modelObj in modelsArray)
                    {
                        var modelId = (string)modelObj["id"];
                        if (!string.IsNullOrWhiteSpace(modelId) &&
                            (modelId.Contains("flash") || modelId.Contains("Flash") ||
                             modelId.Contains("mini") || modelId.Contains("Mini")))
                        {
                            return modelId;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBanner] GetFirstFlashModel error: " + ex.Message);
            }
            return null;
        }

        // saveSettings desde el panel: { chatModel, agentModel, tone, language, readonly }.
        private void HandleSaveSettings(string json)
        {
            try
            {
                EnsureSettings();
                var j = JObject.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);

                var chatModel = (string)j["chatModel"];
                if (!string.IsNullOrWhiteSpace(chatModel) && chatModel != _model)
                {
                    Log.Info($"[GxBrain] ChatModel cambiado desde Ajustes: '{_model}' → '{chatModel}'.");
                    _model = chatModel; _gxSettings.ChatModel = chatModel;
                }

                var agentModel = (string)j["agentModel"];
                if (agentModel != null && agentModel != _agentModel)
                {
                    Log.Info($"[GxBrain] AgentModel cambiado desde Ajustes: '{_agentModel}' → '{agentModel}'.");
                    _agentModel = agentModel; _gxSettings.AgentModel = agentModel;
                }

                // Idioma ANTES que tono: EnsureThinkingPhrases (más abajo) usa _language para generar/
                // leer el caché correcto — si corriera con el idioma viejo, seguiría trayendo frases del
                // idioma anterior aunque el usuario haya cambiado ambos en el mismo guardado.
                var lang = (string)j["language"];
                bool languageChanged = !string.IsNullOrWhiteSpace(lang) && lang != _language;
                if (!string.IsNullOrWhiteSpace(lang)) { _language = lang; _gxSettings.Language = lang; }

                var tone = (string)j["tone"];
                bool toneChanged = !string.IsNullOrWhiteSpace(tone) && tone != _toneId;
                if (!string.IsNullOrWhiteSpace(tone)) { _toneId = tone; _gxSettings.Tone = tone; }

                // Las frases de "pensando" quedan cacheadas por tono+idioma (ver EnsureThinkingPhrases).
                // El cliente manda 'tone' SIEMPRE (aunque no haya cambiado) junto con 'language' en cada
                // guardado — por eso este chequeo va SUELTO (no como "else" del bloque de arriba): si
                // fuera un else, cambiar solo el idioma nunca entraba aquí porque 'tone' siempre viene no
                // vacío. Se limpia el tono ACTUAL (ya actualizado si cambió) ante CUALQUIERA de los dos
                // cambios, para forzar a EnsureThinkingPhrases a releer/regenerar con la combinación
                // correcta (bug real reportado: cambiar a portugués seguía mostrando "Validando contra
                // GeneXus" en español, porque el chequeo viejo nunca se ejecutaba).
                if (toneChanged || languageChanged)
                {
                    ToneLibrary.Get(_toneId).ThinkingPhrases.Clear();
                    EnsureThinkingPhrases(_toneId);
                }

                var ro = j["readonly"];
                if (ro != null && ro.Type == JTokenType.Boolean) SetReadOnlyRequest((bool)ro);

                var el = j["enableLogging"];
                if (el != null && el.Type == JTokenType.Boolean) { _gxSettings.EnableLogging = (bool)el; NLogConfigurator.SetEnabled((bool)el); }

                var to = j["chatTimeoutSeconds"];
                if (to != null && int.TryParse(to.ToString(), out var sec) && sec > 0)
                    _gxSettings.ChatTimeoutSeconds = sec;

                var docsExcluded = j["docsExcludedObjects"];
                if (docsExcluded != null) _gxSettings.DocsExcludedObjects = (string)docsExcluded ?? "";

                _tone = ResolveToneText(_toneId, _language);
                _settingsSvc.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, _gxSettings);
                Log.Info($"[GxBrain] Settings guardados: model={_model} tone={_toneId} lang={_language} ro={_readonly}.");
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleSaveSettings: " + ex.Message); }
        }

        // Modo solo lectura: lo pedido (ajustes) frente a lo vigente (_readonly). Activar con una escritura,
        // validación o diff en curso toma efecto cuando termina (incluidos su deshacer y temporales); desactivar
        // es inmediato. Ver ReadOnlyModeSwitch. _readonly es lo vigente (espejo de _readonlySwitch.Applied).
        private readonly ReadOnlyModeSwitch _readonlySwitch = new ReadOnlyModeSwitch(true);

        private void InitReadOnlyFromSettings()
        {
            _readonlySwitch.Request(_gxSettings.ReadOnly, IsApplyInProgress);
            _readonly = _readonlySwitch.Applied;
        }

        /// <summary>Pide el modo solo lectura. Devuelve true si ya rige; false si queda pendiente.</summary>
        private bool SetReadOnlyRequest(bool readOnly)
        {
            bool now = _readonlySwitch.Request(readOnly, IsApplyInProgress, PhasesActiveForReadOnly());
            _readonly = _readonlySwitch.Applied;
            _gxSettings.ReadOnly = _readonlySwitch.Requested;
            if (!now) Log.Info("[Settings] Solo lectura pedido con una operación en curso: entra en vigor al terminar.");
            return now;
        }

        /// <summary>Al terminar una escritura, validación o diff: aplica el modo solo lectura pendiente, si lo hay.</summary>
        private void SyncReadOnlyAfterOperation()
        {
            if (_readonlySwitch.OnOperationEnded(IsApplyInProgress, PhasesActiveForReadOnly()))
                Log.Info("[Settings] Solo lectura entra en vigor: terminó la operación en curso.");
            _readonly = _readonlySwitch.Applied;
        }

        private bool PhasesActiveForReadOnly() => _phaseOrch != null && _phaseOrch.IsActive;

        // El orquestador de fases consulta el modo vigente antes de deshacer (con solo lectura no escribe).
        private void WireReadOnlyToPhases()
        {
            if (_phaseOrch != null) _phaseOrch.ReadOnly = () => _readonlySwitch.Applied;
        }

        // Aviso de solo lectura activado con fases en curso: se entrega una sola vez, en el siguiente validate/apply.
        private string TakePhaseNoticePrefix()
            => _readonlySwitch.TakePhaseNotice() ? Mcp.Execution.ReadOnlyTexts.PhaseNotice(_language) + "\n\n" : "";

        private static readonly string[] SupportedLanguages = { "es", "en", "pt" };

        // JObject con los 3 idiomas de la UI de un tono: {es:{...}, en:{...}, pt:{...}}. Se manda
        // TODO junto (no solo el idioma activo) para que cambiar el idioma en Ajustes sea instantáneo
        // en el cliente, sin depender de un round-trip al servidor ni de recargar el panel.
        private static JObject BuildToneUiAllLanguages(ToneDefinition t)
        {
            var o = new JObject();
            foreach (var lang in SupportedLanguages)
            {
                var d = UiFor(t, lang);
                var jo = new JObject();
                if (d != null) foreach (var kv in d) jo[kv.Key] = kv.Value;
                o[lang] = jo;
            }
            return o;
        }

        // Igual criterio que BuildToneUiAllLanguages, pero para los labels fijos del chrome (PanelLabels).
        private static JObject BuildLabelsAllLanguages()
        {
            var o = new JObject();
            foreach (var lang in SupportedLanguages)
                o[lang] = JObject.FromObject(PanelLabels.Build(lang));
            return o;
        }

        // JSON que consume gxInitSettings(): tono actual + lista de tonos (con UI en los 3 idiomas) +
        // labels del chrome (en los 3 idiomas) — el cliente elige qué idioma mostrar y puede cambiarlo
        // sin volver a pedirle nada al servidor (ver onLangChange en el JS del panel).
        private string BuildSettingsJson()
        {
            EnsureSettings();
            var def = ToneLibrary.Get(_toneId);
            var ui  = UiFor(def, _language);

            var tones = new JArray();
            // Orden del selector: "Normal" (default) primero y el resto alfabético por nombre visible.
            var esCmp = StringComparer.Create(new System.Globalization.CultureInfo("es-ES"), true);
            var ordered = ToneLibrary.All
                .OrderBy(t => string.Equals(t.Id, "default", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(t => t.DisplayName ?? t.Id, esCmp);
            foreach (var t in ordered)
            {
                tones.Add(new JObject
                {
                    ["id"]   = t.Id,
                    ["name"] = t.DisplayName,
                    ["ui"]   = BuildToneUiAllLanguages(t)
                });
            }

            var o = new JObject
            {
                ["agentModel"]      = string.IsNullOrWhiteSpace(_agentModel) ? (_model ?? "") : _agentModel,
                ["reasoningEffort"] = string.IsNullOrWhiteSpace(_reasoningEffort) ? "medium" : _reasoningEffort,
                ["tone"]            = _toneId,
                ["tonePreview"]     = ui != null && ui.ContainsKey("tone_preview") ? ui["tone_preview"] : "",
                ["language"]        = _language,
                ["settingLanguage"] = _language,
                ["readonly"]        = _readonlySwitch.Requested,
                ["enableLogging"]   = _gxSettings?.EnableLogging ?? false,
                ["chatTimeoutSeconds"] = (_gxSettings != null && _gxSettings.ChatTimeoutSeconds > 0) ? _gxSettings.ChatTimeoutSeconds : 300,
                ["docsExcludedObjects"] = _gxSettings?.DocsExcludedObjects ?? "",
                ["tones"]           = tones,
                ["labelsAll"]       = BuildLabelsAllLanguages()
            };
            return o.ToString(Formatting.None);
        }

    }
}
