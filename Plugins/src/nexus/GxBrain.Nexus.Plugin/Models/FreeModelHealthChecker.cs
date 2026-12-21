using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Runner;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Models
{
    /// <summary>
    /// Comprueba qué modelos gratis responden de verdad (catálogo GET /api/model + prueba real con
    /// sesión temporal, máx. 3 en paralelo) y mantiene el conjunto de IDs a ocultar. Los no gratis no se prueban.
    /// </summary>
    public sealed class FreeModelHealthChecker
    {
        private static readonly GxLogger Log = GxLogger.For<FreeModelHealthChecker>();
        private const int MaxParallel = 3;
        private const int ProbeTimeoutSec = 25;
        private const string ProbePrompt = "Responde solo: ok";

        private readonly OpenCodeHttpClient _client;
        private readonly FreeModelHealthCache _cache;
        private readonly object _lock = new object();
        private HashSet<string> _catalogExcluded = new HashSet<string>(StringComparer.Ordinal);

        public FreeModelHealthChecker(OpenCodeHttpClient client, FreeModelHealthCache cache)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        // Misma regla que el panel (populateModels) y GetFirstFreeModel.
        public static bool IsFreeId(string fullId) =>
            !string.IsNullOrEmpty(fullId) && (fullId.Contains("free") || fullId.StartsWith("opencode/", StringComparison.Ordinal));

        /// <summary>IDs gratis a ocultar ahora: fallo vigente en caché + deshabilitados en el catálogo.</summary>
        public HashSet<string> GetHiddenIds()
        {
            var set = _cache.FailedIds(DateTime.UtcNow);
            lock (_lock) set.UnionWith(_catalogExcluded);
            return set;
        }

        /// <summary>Motivo registrado del fallo de un modelo (null si no hay, p. ej. excluido por catálogo).</summary>
        public string GetFailureReason(string modelId) => _cache.GetError(modelId);

        /// <summary>Ejecuta el chequeo completo (bloqueante; llamar desde Task.Run). Devuelve cuántos modelos probó.</summary>
        public int Run(CancellationToken token)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int purged = _cache.PurgeServeAuthEntries();
            if (purged > 0) Log.Warn($"[FreeModels] Se descartaron {purged} entrada(s) de la caché marcadas por 401 del serve (UnauthorizedError).");
            string catalogJson;
            try { catalogJson = _client.FetchModelCatalogJson(token); }
            catch (Exception ex) when (IsServeAuthError(ex.Message))
            {
                Log.Warn("[FreeModels] El serve rechazó la autenticación (401) al pedir el catálogo; no se marca ningún modelo. " + ex.Message);
                return 0;
            }
            var catalog = JObject.Parse(catalogJson)["data"] as JArray ?? new JArray();

            var candidates = new List<string>();
            var excluded = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in catalog)
            {
                var id = (m["providerID"]?.ToString() ?? "") + "/" + (m["modelID"]?.ToString() ?? m["id"]?.ToString());
                if (!IsFreeId(id) && !IsZeroCost(m)) continue;
                var status = m["status"]?.ToString();
                bool enabled = m["enabled"]?.Value<bool?>() ?? true;
                // 'beta' se acepta (hay modelos gratis oficiales en beta); la prueba real decide.
                if (!enabled || (status != null && status != "active" && status != "beta")) { excluded.Add(id); continue; }
                candidates.Add(id);
            }
            lock (_lock) _catalogExcluded = excluded;

            var pending = candidates.FindAll(id => !_cache.IsFresh(id, DateTime.UtcNow));
            Log.Info($"[FreeModels] Catálogo: {candidates.Count} gratis, {excluded.Count} excluidos, {pending.Count} por probar.");

            Log.Info($"[FreeModels] Inicio del chequeo: {candidates.Count} modelos gratis en el catálogo, {pending.Count} a probar (el resto tiene caché vigente).");
            int okCount = 0, failCount = 0, timeoutCount = 0, authCount = 0;

            using (var gate = new SemaphoreSlim(MaxParallel))
            {
                var tasks = new List<Task>();
                foreach (var id in pending)
                {
                    var modelId = id;
                    tasks.Add(Task.Run(() =>
                    {
                        try
                        {
                            gate.Wait(token);
                            try
                            {
                                var psw = System.Diagnostics.Stopwatch.StartNew();
                                var err = _client.ProbeModel(modelId, ProbePrompt, ProbeTimeoutSec, token);
                                if (IsServeAuthError(err))
                                {
                                    // Falla del serve (no del modelo): no se marca nada en la caché.
                                    Interlocked.Increment(ref authCount);
                                    Log.Warn($"[FreeModels] {modelId}: el serve rechazó la autenticación (401); no se marca el modelo. {err}");
                                    return;
                                }
                                // Política para timeouts: conservadora. Un solo timeout puede ser lentitud
                                // puntual, así que se reintenta una vez; solo se oculta si falla 2 veces.
                                // Los demás errores (auth, 404, vacío, etc.) ocultan de inmediato.
                                if (err != null && IsTimeoutError(err))
                                {
                                    Log.Info($"[FreeModels] {modelId}: timeout en el primer intento, se reintenta una vez.");
                                    err = _client.ProbeModel(modelId, ProbePrompt, ProbeTimeoutSec, token);
                                    if (IsServeAuthError(err)) { Interlocked.Increment(ref authCount); return; }
                                    if (err != null && IsTimeoutError(err)) Interlocked.Increment(ref timeoutCount);
                                }
                                _cache.Record(modelId, err == null, err, DateTime.UtcNow);
                                if (err == null) Interlocked.Increment(ref okCount);
                                else
                                {
                                    Interlocked.Increment(ref failCount);
                                    Log.Info($"[FreeModels] Modelo ocultado: {modelId} — motivo: {err}");
                                }
                                Log.Info($"[FreeModels] {modelId}: {(err == null ? "OK" : "FALLA — " + err)} ({psw.ElapsedMilliseconds}ms)");
                            }
                            finally { gate.Release(); }
                        }
                        catch (OperationCanceledException) { Log.Info("[FreeModels] Prueba cancelada: " + modelId); }
                        catch (Exception ex) { Log.Warn($"[FreeModels] Error probando {modelId}: {ex.Message}"); }
                    }, token));
                }
                try { Task.WaitAll(tasks.ToArray()); }
                catch (AggregateException ex) { Log.Warn("[FreeModels] Pruebas terminaron con errores: " + ex.GetBaseException().Message); }
            }
            Log.Info($"[FreeModels] Fin del chequeo en {sw.ElapsedMilliseconds}ms: ok={okCount}, fallidos={failCount} (de ellos timeouts={timeoutCount}), rechazados por auth del serve={authCount}; ocultos totales={GetHiddenIds().Count}.");
            return pending.Count;
        }

        /// <summary>Marca un modelo gratis como no saludable por un fallo real del chat (auth/404/etc.),
        /// guarda en disco y devuelve true si el estado cambió (para refrescar el panel).</summary>
        public bool MarkUnhealthy(string modelId, string reason)
        {
            if (string.IsNullOrEmpty(modelId) || !IsFreeId(modelId)) return false;
            var already = _cache.FailedIds(DateTime.UtcNow).Contains(modelId);
            var r = string.IsNullOrEmpty(reason) ? "error" : (reason.Length > 300 ? reason.Substring(0, 300) : reason);
            _cache.Record(modelId, false, r, DateTime.UtcNow);
            Log.Info($"[FreeModels] Modelo ocultado al instante: {modelId} — motivo: {r}");
            return !already;
        }

        public static bool IsTimeoutError(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            var e = err.ToLowerInvariant();
            return e.Contains("timeout") || e.Contains("timed out") || e.Contains("no respondió") || e.Contains("no respondio")
                || e.Contains("no inició") || e.Contains("no inicio") || e.Contains("no completó");
        }

        /// <summary>true si el error es el 401 de autenticación del propio opencode serve (no del proveedor).
        /// Los errores del proveedor llegan en el turno fallido: "opencode: el turno falló. {error}".</summary>
        public static bool IsServeAuthError(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            if (err.IndexOf("UnauthorizedError", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (err.IndexOf("el turno falló", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return err.IndexOf("opencode serve respondió 401", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>true si el error indica un fallo permanente del modelo (auth/clave/404/inexistente).</summary>
        public static bool IsFatalModelError(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            // El 401 de opencode serve (contraseña Basic) no es culpa del modelo.
            if (IsServeAuthError(err)) return false;
            var e = err.ToLowerInvariant();
            foreach (var k in new[] { "401", "403", "404", "unauthorized", "forbidden", "api key", "api_key", "apikey",
                                      "authentication", "credential", "missing key", "no api", "not found",
                                      "does not exist", "unknown model", "model not found", "modelnotfound" })
                if (e.Contains(k)) return true;
            return false;
        }

        private static bool IsZeroCost(JToken m)
        {
            var c = m["cost"];
            var first = c is JArray a ? (a.Count > 0 ? a[0] : null) : c;
            if (first == null) return false;
            return (first["input"]?.Value<double?>() ?? 1) == 0 && (first["output"]?.Value<double?>() ?? 1) == 0;
        }
    }
}
