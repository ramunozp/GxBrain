using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Gestión y persistencia de la sesión opencode: mapeo GxBrain session → opencode session,
    // resumen acumulado por sesión, y el archivo JSON que sobrevive a reinicios del coordinator.
    public sealed partial class OpenCodeHttpClient
    {
        // GxBrain sessionId → opencode session ID ("ses_...")
        private readonly Dictionary<string, string> _sessionMap =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Sesiones que ya recibieron el contexto estático via noReply (tipo → sesionId)
        // Clave: "{gxSessionId}::{agentType}" para invalidar cuando cambia el tipo de objeto
        private readonly HashSet<string> _staticInjectedSessions =
            new HashSet<string>(StringComparer.Ordinal);

        // Archivo JSON que persiste el mapeo GxBrain session → opencode session para
        // sobrevivir a reinicios del coordinator (mientras el opencode serve siga corriendo).
        private string _sessionMapFile;

        // Resumen acumulado por sesión GxBrain (gxSessionKey → texto), construido en SEGUNDO PLANO
        // turno a turno (ver SetSessionSummary / GxBrainCoordinator.FireBackgroundTurnSummary).
        // Cuando el reset adaptativo (ver Run()) tiene que tirar el historial completo de la sesión
        // opencode (por acumulación de noReply o respuesta vacía), esto es lo que se inyecta en la
        // sesión NUEVA en vez de arrancar en blanco — preserva continuidad sin arrastrar el historial
        // completo que fue lo que infló el contexto en primer lugar.
        //
        // Pedido explícito del usuario (2026-07-19): nunca imponer un tope de líneas/caracteres que
        // descarte texto viejo sin que ningún LLM lo haya visto — "perder información es catastrófico".
        // Por eso esto ya NO se acumula agregando líneas con un tope duro (MaxSummaryLines, versión
        // anterior): GxBrainCoordinator.FireBackgroundTurnSummary le pasa al LLM el resumen actual +
        // el turno nuevo completo (sin truncar) y le pide un resumen actualizado que integre ambos —
        // es el propio modelo quien decide qué sigue siendo relevante. Aquí solo se guarda el resultado
        // de ese merge, reemplazando el anterior entero.
        private readonly Dictionary<string, string> _sessionSummaries =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Resumen acumulado actual de la sesión (o null si todavía no hubo ningún turno resumido).
        // Lo consume GxBrainCoordinator para (a) armar el prompt de merge del próximo turno y (b) el
        // bloque de Historial que se manda en cada prompt (BuildRecentHistoryBlock), en vez de los
        // turnos crudos de la sesión completa.
        public string GetSessionSummary(string gxSessionId)
        {
            var key = gxSessionId ?? "__default__";
            lock (_sessionLock)
            {
                _sessionSummaries.TryGetValue(key, out var summary);
                return summary;
            }
        }

        // Reemplaza el resumen acumulado de la sesión por el que ya viene MERGEADO (resumen anterior +
        // turno nuevo) desde GxBrainCoordinator — ahí se decidió qué conservar, sin límite de longitud
        // impuesto por este método. Llamado desde segundo plano, DESPUÉS de que el usuario ya recibió
        // su respuesta — nunca agrega latencia visible al turno real.
        public void SetSessionSummary(string gxSessionId, string mergedSummary)
        {
            if (string.IsNullOrWhiteSpace(mergedSummary)) return;
            var key = gxSessionId ?? "__default__";
            lock (_sessionLock) { _sessionSummaries[key] = mergedSummary.Trim(); }
        }

        // Hash corto y determinístico (dentro del proceso, que es todo lo que necesita
        // _staticInjectedSessions — es un HashSet en memoria, no persiste entre reinicios) del contenido
        // de un bloque de contexto, para usar como parte de la key de dedup de inyección.
        private static string ComputeContentHash(string content)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(content ?? string.Empty));
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private string GetOrCreateSession(LlmRunOptions options, CancellationToken externalToken)
        {
            var gxSessionId = options.SessionId ?? "__default__";

            lock (_sessionLock)
            {
                if (_sessionMap.TryGetValue(gxSessionId, out var existing))
                {
                    Log.Info($"[HttpClient] Reutilizando sesión opencode '{existing}' para GxSession={gxSessionId}.");
                    return existing;
                }
            }

            var newId = CreateOpenCodeSession(options, externalToken);

            lock (_sessionLock)
            {
                _sessionMap[gxSessionId] = newId;
            }

            SaveSessionMap();

            return newId;
        }

        private string CreateOpenCodeSession(LlmRunOptions options, CancellationToken externalToken)
        {
            // API 2.x: POST /api/session acepta 'agent'; el modelo se fija luego con /session/{id}/model
            var body = new JObject();
            if (!string.IsNullOrWhiteSpace(options.AgentType))
                body["agent"] = options.AgentType;

            var url  = ApiUrl("session");
            var json = PostJson(url, body.ToString(Formatting.None), externalToken, timeoutSecondsOverride: options.TimeoutSeconds);

            var obj = JObject.Parse(json);
            var id  = obj["data"]?["id"]?.ToString();
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException($"opencode no retornó session ID. Respuesta: {json}");

            Log.Info($"[HttpClient] Sesión opencode creada: '{id}'.");
            return id;
        }

        public void InvalidateSession(string gxSessionId)
        {
            var key = gxSessionId ?? "__default__";
            string oldSessionId = null;
            lock (_sessionLock)
            {
                _sessionMap.TryGetValue(key, out oldSessionId);
                _sessionMap.Remove(key);
                _staticInjectedSessions.RemoveWhere(k => k.StartsWith(key + "::", StringComparison.Ordinal));
                if (oldSessionId != null)
                {
                    _noReplyStats.Remove(oldSessionId);
                    _postMessageCount.Remove(oldSessionId);
                    _previousEmptyResponse.Remove(oldSessionId);
                }
            }
            SaveSessionMap();
        }

        // ── Persistencia del mapeo de sesiones (sobrevive a reinicios del coordinator) ─

        private void LoadSessionMap()
        {
            if (string.IsNullOrWhiteSpace(_sessionMapFile) || !File.Exists(_sessionMapFile))
                return;
            try
            {
                var json = File.ReadAllText(_sessionMapFile, Encoding.UTF8);
                var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    lock (_sessionLock)
                    {
                        foreach (var kv in dict)
                            if (!_sessionMap.ContainsKey(kv.Key))
                                _sessionMap[kv.Key] = kv.Value;
                    }
                    Log.Info($"[HttpClient] Mapa de sesiones cargado desde '{_sessionMapFile}': {dict.Count} entrada(s).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo cargar el mapa de sesiones: {ex.Message}");
            }
        }

        private void SaveSessionMap()
        {
            if (string.IsNullOrWhiteSpace(_sessionMapFile))
                return;
            try
            {
                Dictionary<string, string> copy;
                lock (_sessionLock) { copy = new Dictionary<string, string>(_sessionMap); }
                var dir = Path.GetDirectoryName(_sessionMapFile);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonConvert.SerializeObject(copy, Formatting.Indented);
                File.WriteAllText(_sessionMapFile, json, Encoding.UTF8);
                Log.Info($"[HttpClient] Mapa de sesiones guardado en '{_sessionMapFile}': {copy.Count} entrada(s).");
            }
            catch (Exception ex)
            {
                Log.Warn($"[HttpClient] No se pudo guardar el mapa de sesiones: {ex.Message}");
            }
        }
    }
}
