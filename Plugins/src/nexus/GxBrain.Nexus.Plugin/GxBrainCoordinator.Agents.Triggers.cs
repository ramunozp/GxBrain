using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin
{
    // Motor de agentes autónomos de KB (ver CURRENT_TASK_SPEC.md). Carga AgentDefinition desde
    // Plugins/knowledge/agents/ + {gxBrainDir}/agents/ (AgentLoader), se suscribe a los eventos
    // reales del SDK que disparan cada trigger, y arma/propone el plan de un agente reutilizando
    // el MISMO pipeline de aprobación que usa el chat (ValidateAndCorrect + tarjeta con botones) —
    // ningún agente escribe en la KB sin aprobación explícita del usuario.
    //
    // Este archivo: estado en memoria (dedup, semáforos por objeto, freno anti-bucle), suscripción
    // a los eventos del SDK (AfterOpenDocument/BeforeSaveDocument/AfterSaveDocument) y el despacho
    // común TriggerAgents que decide qué agentes corren. El resto de la responsabilidad de agentes
    // vive en los demás archivos GxBrainCoordinator.Agents.*.cs (Execution, Messaging,
    // CodeSuggestions, EnabledState, Wizard, Commands, Phases).
    public partial class GxBrainCoordinator
    {
        private IAgentLoader _agentLoader;

        // Los modelos free (ver IsFreeModel) suelen tener límite de tasa/capacidad compartida más
        // estricto que los pagos — llamarlos en paralelo aumenta el riesgo de respuestas truncadas
        // (reproducido en vivo, 2026-07-28: una corrida de 4 agentes en paralelo contra un modelo
        // free devolvió "finish":"unknown" en una de ellas, cortada a mitad de razonamiento). Este
        // gate serializa las llamadas al LLM de agentes de fondo únicamente cuando el modelo
        // configurado es free — con modelo de pago no se toma (los slots de AgentServePool corren
        // en paralelo como siempre, ahora con configuración aislada por slot, ver AgentServePool).
        private readonly SemaphoreSlim _freeModelGate = new SemaphoreSlim(1, 1);

        private static bool IsFreeModel(string model) =>
            !string.IsNullOrWhiteSpace(model) && model.IndexOf("free", StringComparison.OrdinalIgnoreCase) >= 0;

        private readonly object _agentStateLock = new object();
        // Clave "tipo::nombre" → instancia de IGxDocument de la última apertura vista. Cerrar y
        // reabrir un objeto SIEMPRE crea una instancia NUEVA de IGxDocument (la vieja queda
        // descartada) — comparar por REFERENCIA es la única señal confiable de "esto es una
        // apertura genuina" vs. "esto es un refresh/refoco de la misma pestaña que ya estaba
        // abierta". Bug real, reproducido en vivo (2026-07-21): el diseño anterior guardaba un
        // bool y solo lo corregía a false cuando llegaba OTRO AfterOpenDocument de un objeto
        // DISTINTO (reconciliando contra OpenedDocuments()) — si el usuario cerraba y reabría el
        // MISMO objeto sin que pasara nada más en el medio, el bool nunca se corregía y el
        // re-open genuino se descartaba como si fuera un refresco.
        private readonly Dictionary<string, IGxDocument> _agentOpenDoc = new Dictionary<string, IGxDocument>(StringComparer.OrdinalIgnoreCase);
        // Clave "tipo::nombre" → ¿estaba Dirty ANTES del save? Capturado en BeforeSaveDocument;
        // sin esto no se puede distinguir un guardado con cambios reales de un Ctrl+S sin cambios.
        private readonly Dictionary<string, bool> _agentDirtyBeforeSave = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // runKey → (label, hora de inicio) — corridas de agente EN CURSO ahora mismo. Se empuja al
        // panel (#agentStatus) cada vez que cambia, para que el usuario vea "trabajando en X" mientras
        // dura (puede ser varios minutos con ciclos de Sentinel) — antes solo se avisaba al terminar, y
        // una corrida larga o cancelada parecía silencio total. StartedAtUnixMs viaja al panel para que
        // el tiempo transcurrido se calcule y actualice en vivo del lado del JS (setInterval) — sin
        // esto, un texto fijo tipo "esperando turno" quedaba clavado igual si el agente se colgaba de
        // verdad, sin ninguna señal de que algo no estaba avanzando (pedido explícito del usuario,
        // 2026-07-22, tras un cuelgue real de 10+ minutos sin cambio visible en el aviso).
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, AgentRunStatus> _activeAgentRuns
            = new System.Collections.Concurrent.ConcurrentDictionary<string, AgentRunStatus>();

        private struct AgentRunStatus
        {
            public string Label;
            public string Object;
            public long StartedAtUnixMs;
        }
        // Clave "tipo::nombre" → nombres de agente que ya avisaron "nada nuevo" (sin cambios / ya
        // había una sugerencia pendiente) para ESE objeto desde la última modificación real. Evita
        // el spam de reabrir el mismo objeto muchas veces sin editarlo — cada reapertura sin cambios
        // reales repetía el mismo mensaje en el chat (reportado en vivo, 2026-07-21). Se limpia por
        // completo para ese objeto en cuanto se detecta una modificación real (on_modify), para que
        // la próxima corrida vuelva a avisar con resultado fresco.
        private readonly Dictionary<string, HashSet<string>> _agentNoChangeNotified
            = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        // Hash del último plan aplicado con éxito por cada agente sobre cada objeto.
        // Clave: "agentName::objType::objName". Valor: hash SHA256 base64 del plan.
        // Si un agente vuelve a proponer el mismo plan sobre el mismo objeto, se saltea
        // sin re-ejecutar ni mostrar mensaje — el trabajo ya se hizo en la corrida anterior.
        // Se invalida cuando el objeto es modificado por el usuario (SafeHandleAfterSave) o
        // por un plan de chat/terminal (HandleApprove, ApplyPlanCore).
        private readonly ConcurrentDictionary<string, string> _agentAppliedPlanHashes
            = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly object _appliedHashesFileLock = new object();
        private string _appliedHashesFilePath;

        private void LoadAgentAppliedHashes()
        {
            if (string.IsNullOrWhiteSpace(_appliedHashesFilePath) || !File.Exists(_appliedHashesFilePath))
                return;
            try
            {
                var json = File.ReadAllText(_appliedHashesFilePath, Encoding.UTF8);
                var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    foreach (var kv in dict)
                        _agentAppliedPlanHashes[kv.Key] = kv.Value;
                    Log.Info($"[GxBrain] Hashes de planes de agente cargados: {dict.Count} entrada(s).");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] No se pudieron cargar los hashes de planes de agente: {ex.Message}");
            }
        }

        private void SaveAgentAppliedHashes()
        {
            if (string.IsNullOrWhiteSpace(_appliedHashesFilePath))
                return;
            try
            {
                Dictionary<string, string> copy;
                lock (_appliedHashesFileLock)
                {
                    copy = new Dictionary<string, string>(_agentAppliedPlanHashes);
                    var json = JsonConvert.SerializeObject(copy, Formatting.Indented);
                    var dir = Path.GetDirectoryName(_appliedHashesFilePath);
                    if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllText(_appliedHashesFilePath, json, Encoding.UTF8);
                }
                Log.Info($"[GxBrain] Hashes de planes de agente guardados: {copy.Count} entrada(s).");
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] No se pudieron guardar los hashes de planes de agente: {ex.Message}");
            }
        }
        // Claves "tipo::nombre" para las que la PRÓXIMA apertura genuina hay que ignorar a efectos de
        // disparar agentes on_open. Bug real, reproducido (2026-07-22, log GxBrain.2026-07-22.log):
        // TryOpenAffectedObjects reabre el objeto (open_kb_objects) para refrescar el editor después
        // de aplicar un plan — GxBrain aplica un plan (agente o chat), reabre el objeto que acaba de
        // tocar para que el editor muestre el contenido nuevo, y esa reapertura programática crea una
        // instancia NUEVA de IGxDocument → pasa el chequeo de "apertura genuina" → dispara on_open de
        // nuevo sobre el MISMO objeto que recién se terminó de procesar. Con un agente on_open+write,
        // esto es un auto-disparo: la corrida se re-lanza sobre sí misma cada vez que escribe algo,
        // compite por el mismo proceso opencode con la corrida anterior (verificado: la 2da corrida
        // tardó 116s vs 42s la 1ra, con una tool call abortada a mitad de camino) y desperdicia una
        // llamada de LLM completa por cada reapertura de refresco.
        private readonly HashSet<string> _suppressNextOnOpen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Llamado ANTES de reabrir un objeto programáticamente (TryOpenAffectedObjects) para que el
        // AfterOpenDocument que esa reapertura dispara no cuente como apertura genuina del usuario.
        private void SuppressNextOnOpen(string objType, string objName)
        {
            lock (_agentStateLock) { _suppressNextOnOpen.Add(AgentKeyOf(objType, objName)); }
        }

        // Semáforo POR OBJETO (Tarea 3, corrida 2026-07-23_182253): reemplaza el semáforo global
        // anterior. Bug real, reproducido (2026-07-22, log GxBrain.2026-07-22.log): abrir varios
        // objetos seguidos disparaba varias corridas en PARALELO (Task.Run libre, sin límite), todas
        // contra el MISMO proceso opencode local (un solo puerto) — se pisaban entre sí y cada una
        // tardaba más que sola. El semáforo global original serializaba TODA corrida de agente contra
        // cualquier otra, aunque actuaran sobre objetos distintos — pedido explícito del usuario:
        // "podría ser en paralelo siempre que no actúen sobre el mismo objeto". Cada objeto
        // (AgentKeyOf(objType, objName)) obtiene su propio SemaphoreSlim(1,1): dos agentes sobre el
        // MISMO objeto siguen serializados exactamente como antes; sobre objetos DISTINTOS corren en
        // paralelo. Conteo de referencias para limpiar entradas que ya nadie usa/espera (patrón
        // keyed-semaphores, ver 02_researcher_findings.md).
        private sealed class RefCountedSemaphore
        {
            public readonly System.Threading.SemaphoreSlim Semaphore = new System.Threading.SemaphoreSlim(1, 1);
            public int RefCount;
        }

        private readonly Dictionary<string, RefCountedSemaphore> _perObjectAgentSemaphores
            = new Dictionary<string, RefCountedSemaphore>(StringComparer.OrdinalIgnoreCase);

        // Candado DEDICADO, separado de _agentStateLock/_pendingPlanLock (ver análisis de deadlock en
        // 03_arquitecto_specs.json): las operaciones de este diccionario nunca llaman a ningún método
        // que tome otro lock, así que un candado aislado evita cualquier anidamiento/ciclo.
        private readonly object _perObjectSemaphoreLock = new object();

        // Adquiere el permiso del objeto (bloqueante). El incremento de RefCount ocurre DENTRO del
        // lock, ANTES del Wait — así cualquier entrada con un waiter registrado nunca puede ser
        // removida por ReleaseObjectAgentSlot mientras haya alguien esperando/usando el permiso. El
        // Wait (que puede durar minutos) se hace SIEMPRE fuera del lock, para no bloquear a otros
        // objetos mientras este espera su turno.
        private System.Threading.SemaphoreSlim AcquireObjectAgentSlot(string objKey)
        {
            RefCountedSemaphore entry;
            lock (_perObjectSemaphoreLock)
            {
                if (!_perObjectAgentSemaphores.TryGetValue(objKey, out entry))
                {
                    entry = new RefCountedSemaphore();
                    _perObjectAgentSemaphores[objKey] = entry;
                }
                entry.RefCount++;
            }
            entry.Semaphore.Wait();
            return entry.Semaphore;
        }

        // Libera el permiso del objeto. Release + decremento + eventual Remove/Dispose ocurren en la
        // MISMA sección crítica que AcquireObjectAgentSlot, atómico respecto de una adquisición
        // concurrente. Dispose solo cuando RefCount==0 (nadie tiene ni espera el permiso) — seguro.
        private void ReleaseObjectAgentSlot(string objKey)
        {
            lock (_perObjectSemaphoreLock)
            {
                if (!_perObjectAgentSemaphores.TryGetValue(objKey, out var entry)) return;
                entry.Semaphore.Release();
                entry.RefCount--;
                var currentCount = entry.Semaphore.CurrentCount;
                if (entry.RefCount <= 0)
                {
                    _perObjectAgentSemaphores.Remove(objKey);
                    entry.Semaphore.Dispose();
                }
                Log.Info($"[GxBrain] Semáforo por objeto '{objKey}': LIBERADO (CurrentCount={currentCount}, RefCount={entry.RefCount}).");
            }
        }

        // ── Freno anti-bucle de auto-disparo (Tarea 1, corrida 2026-07-23_182253) ───────────────
        // Cuando un agente registrado en on_modify auto-aplica su propio cambio (comentario inerte
        // insertado por _execEngine.Execute directo, o vía el flush de _pendingBatch), el Save de ese
        // cambio dispara AfterSaveDocument -> SafeHandleAfterSave -> TriggerAgents(OnModify) sobre el
        // MISMO objeto: sin freno, el mismo agente podría re-dispararse sobre sí mismo en cadena. Este
        // registro corto marca "agente X está por auto-aplicar sobre objeto Y" ANTES de la escritura
        // real, y TriggerAgents lo consulta/consume al llegar el auto-disparo inmediato. No bloquea que
        // OTRO agente reaccione al mismo cambio, ni que el MISMO agente reaccione más adelante a una
        // modificación genuina distinta.
        // Clave externa = AgentKeyOf(objType, objName); clave interna = nombre del agente; valor =
        // timestamp unix ms en que se puso la marca. Protegido por _agentStateLock (mismo candado que
        // ya protege SafeHandleBeforeSave/SafeHandleAfterSave) para garantizar barrera de memoria entre
        // el hilo que escribe y el hilo (el que sea) en que el SDK emita AfterSaveDocument.
        private readonly Dictionary<string, Dictionary<string, long>> _agentSelfAppliedGuard
            = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);

        // Ventana de seguridad: el re-disparo por auto-aplique es prácticamente inmediato (consecuencia
        // directa del Save). Esta ventana solo cubre un Save lento del SDK y garantiza que la marca
        // jamás sobreviva a un ciclo de edición humano real posterior.
        private const long AgentSelfRetriggerWindowMs = 30000;

        // Registra que 'agentName' está por auto-aplicar sobre AgentKeyOf(objType, objName). Se llama
        // SIEMPRE antes de la escritura real (FlushPendingBatchForObject / _execEngine.Execute).
        // Idempotente: si ya había marca del mismo agente sobre el mismo objeto, actualiza el timestamp.
        private void MarkAgentSelfApplied(string agentName, string objType, string objName)
        {
            var objKey = AgentKeyOf(objType, objName);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_agentStateLock)
            {
                if (!_agentSelfAppliedGuard.TryGetValue(objKey, out var map))
                {
                    map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    _agentSelfAppliedGuard[objKey] = map;
                }
                map[agentName ?? string.Empty] = nowMs;
            }
        }

        // Compensación: quita la marca cuando la escritura NO aplicó nada real (no habrá auto-disparo
        // que la consuma) — evita que una marca colgada bloquee, por error, un on_modify genuino
        // posterior del mismo agente sobre el mismo objeto dentro de la ventana.
        private void UnmarkAgentSelfApplied(string agentName, string objType, string objName)
        {
            var objKey = AgentKeyOf(objType, objName);
            lock (_agentStateLock)
            {
                if (!_agentSelfAppliedGuard.TryGetValue(objKey, out var map)) return;
                map.Remove(agentName ?? string.Empty);
                if (map.Count == 0) _agentSelfAppliedGuard.Remove(objKey);
            }
        }

        // Consulta y CONSUME (one-shot) la marca. true = este disparo es el auto-disparo inmediato del
        // propio agente y debe saltearse; false = disparo legítimo, correr normal. Una marca expirada
        // (fuera de AgentSelfRetriggerWindowMs) se remueve igual y devuelve false.
        private bool ShouldSkipSelfRetrigger(string agentName, string objType, string objName)
        {
            var objKey = AgentKeyOf(objType, objName);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_agentStateLock)
            {
                if (!_agentSelfAppliedGuard.TryGetValue(objKey, out var map)) return false;
                if (!map.TryGetValue(agentName ?? string.Empty, out var ts)) return false;

                map.Remove(agentName ?? string.Empty);
                if (map.Count == 0) _agentSelfAppliedGuard.Remove(objKey);

                return (nowMs - ts) <= AgentSelfRetriggerWindowMs;
            }
        }

        // ── Bloqueo por objeto + pospuesta de corridas de agente (D2/C3) ─────────────────────────
        // Corridas de agente pospuestas porque el objeto tenía un plan activo (IsObjectLockedByActivePlan,
        // C4) en el momento del disparo. Clave = AgentKeyOf(objType, objName). Protegida por
        // _agentStateLock (mismo candado que el resto del estado en memoria de este archivo). Política:
        // pospuesta (NUNCA descarte) — se re-despacha cuando el plan que bloqueaba el objeto se resuelve
        // (ver ReleaseAgentsWaitingForObject, llamado desde Approve.cs/PanelWiring.cs/Phases.cs, C7).
        private readonly Dictionary<string, List<DeferredAgentRun>> _agentsAwaitingObjectUnlock
            = new Dictionary<string, List<DeferredAgentRun>>(StringComparer.OrdinalIgnoreCase);

        private sealed class DeferredAgentRun
        {
            public AgentDefinition Agent;
            public string ObjType;
            public string ObjName;
        }

        // Encola 'agent' para re-despacharse sobre objType:objName cuando el objeto se libere. De-duplica
        // por (agent.Name, objKey) — abrir/disparar el mismo objeto varias veces mientras sigue bloqueado
        // no debe acumular la misma corrida N veces en la cola.
        private void DeferAgentRun(AgentDefinition agent, string objType, string objName)
        {
            var objKey = AgentKeyOf(objType, objName);
            bool dispatchNow = false;
            lock (_agentStateLock)
            {
                // Re-chequeo atómico (fix carrera "enqueue-after-release", 2026-07-23): el chequeo de
                // IsObjectLockedByActivePlan que motivó esta llamada se hizo en RunAgent ANTES de tomar
                // este lock. Entre ese chequeo y este punto, un ReleaseAgentsWaitingForObject concurrente
                // (mismo _agentStateLock) puede haber corrido completo y no haber encontrado nada que
                // liberar porque esta entrada todavía no existía — dejando la corrida huérfana para
                // siempre en la cola. Al re-comprobar la condición DENTRO de la misma sección crítica que
                // usa el liberador, cualquier release concurrente queda serializado respecto de este
                // chequeo: o corrió completo antes (y acá detectamos que ya no está bloqueado, así que no
                // encolamos) o corre completo después (y encuentra esta entrada recién agregada).
                if (!IsObjectLockedByActivePlan(objType, objName))
                {
                    dispatchNow = true;
                }
                else
                {
                    if (!_agentsAwaitingObjectUnlock.TryGetValue(objKey, out var list))
                    {
                        list = new List<DeferredAgentRun>();
                        _agentsAwaitingObjectUnlock[objKey] = list;
                    }
                    if (list.Any(d => string.Equals(d.Agent?.Name, agent?.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        Log.Info($"[GxBrain] Agente '{agent.Name}': ya estaba en cola de espera para {objType}:{objName} — no se duplica.");
                        return;
                    }
                    list.Add(new DeferredAgentRun { Agent = agent, ObjType = objType, ObjName = objName });
                }
            }

            if (dispatchNow)
            {
                // El bloqueo que motivó esta llamada ya se resolvió antes de llegar a encolar — se
                // despacha directo, mismo mecanismo Task.Run que usa ReleaseAgentsWaitingForObject.
                Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} ya no tiene un plan activo al re-chequear — se despacha directo (sin encolar).");
                var capturedAgent = agent;
                var capturedType = objType;
                var capturedName = objName;
                Task.Run(() =>
                {
                    try { RunAgent(capturedAgent, capturedName, capturedType); }
                    catch (Exception ex) { Log.Error($"[GxBrain] Agente '{capturedAgent.Name}' (despacho directo tras re-chequeo en DeferAgentRun) falló.", ex); }
                });
                return;
            }

            // Solo log interno de diagnóstico — no se muestra tarjeta en el chat (pedido explícito del
            // usuario, 2026-07-23): la postergación de un agente automático no aporta valor visible al
            // usuario, el registro de log ya es suficiente para diagnóstico.
            Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} tiene un plan activo — corrida pospuesta hasta que se resuelva.");
        }

        // Re-despacha, best-effort, las corridas de agente pospuestas para 'objType:objName' (o para
        // cualquier objeto con ese nombre si 'objType' no se conoce con certeza en el punto de
        // resolución — ej. fases, que solo listan ObjectNames sin tipo confirmado). Llamado desde los
        // puntos de resolución de plan (C7): Approve.cs, PanelWiring.cs, Phases.cs. Nunca debe tumbar
        // el hilo que resuelve el plan — todo el cuerpo es best-effort con log.
        private void ReleaseAgentsWaitingForObject(string objType, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return;
            var toRelease = new List<DeferredAgentRun>();
            try
            {
                lock (_agentStateLock)
                {
                    var keysToRemove = new List<string>();
                    foreach (var kv in _agentsAwaitingObjectUnlock)
                    {
                        var matches = kv.Value.Where(d =>
                            string.Equals(d.ObjName, objName, StringComparison.OrdinalIgnoreCase)
                            && (string.IsNullOrEmpty(objType) || string.IsNullOrEmpty(d.ObjType)
                                || string.Equals(d.ObjType, objType, StringComparison.OrdinalIgnoreCase))).ToList();
                        if (matches.Count == 0) continue;
                        foreach (var m in matches) kv.Value.Remove(m);
                        toRelease.AddRange(matches);
                        if (kv.Value.Count == 0) keysToRemove.Add(kv.Key);
                    }
                    foreach (var k in keysToRemove) _agentsAwaitingObjectUnlock.Remove(k);
                }
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] ReleaseAgentsWaitingForObject('{objType}:{objName}'): {ex.Message}"); return; }

            foreach (var d in toRelease)
            {
                try
                {
                    if (IsObjectLockedByActivePlan(d.ObjType, d.ObjName))
                    {
                        // Otro plan sigue bloqueando el mismo objeto (ej. una fase siguiente que lo
                        // vuelve a tocar) — se re-encola en vez de correr ahora.
                        DeferAgentRun(d.Agent, d.ObjType, d.ObjName);
                        continue;
                    }
                    var capturedAgent = d.Agent;
                    var capturedType = d.ObjType;
                    var capturedName = d.ObjName;
                    // MISMO mecanismo Task.Run que usan hoy los handlers on_open/on_create/on_modify
                    // (TriggerAgents) — no se inventa un canal nuevo de despacho.
                    Task.Run(() =>
                    {
                        try { RunAgent(capturedAgent, capturedName, capturedType); }
                        catch (Exception ex) { Log.Error($"[GxBrain] Agente '{capturedAgent.Name}' (re-despacho tras liberar {capturedType}:{capturedName}) falló.", ex); }
                    });
                }
                catch (Exception ex) { Log.Warn($"[GxBrain] ReleaseAgentsWaitingForObject: no se pudo re-despachar '{d.Agent?.Name}': {ex.Message}"); }
            }
        }

        // Nombre del agente de fondo CORRIENDO AHORA MISMO, con alcance POR OBJETO (clave
        // AgentKeyOf(objType, objName), mismo criterio que _perObjectAgentSemaphores de la Tarea 3).
        // El modelo en modo kb-agent tiene acceso en vivo a las tools MCP de GxBrain (no solo a lo
        // que devuelve en 'actions') — bug real, reproducido 2026-07-22: llamaba suggest_code_hunks EN
        // VIVO durante su razonamiento, con un agentName inventado ("db-agent" en vez de
        // "revisor-foreach-defined-by") y, en teoría, podría haber llamado set_part_content/add_rule/
        // add_event igual de en vivo, saltándose la regla "los agentes nunca activan código". Este
        // diccionario es el punto de verdad que ExecuteWriteAction consulta para (a) forzar la
        // atribución correcta y (b) rechazar cualquier tool de escritura que no sea segura para un
        // agente autónomo. Entrada agregada/quitada en RunAgentCore, alrededor de agentClient.Run().
        //
        // CORRECCIÓN 2026-07-23 (rechazo del Code Reviewer sobre esta misma corrida): antes era un
        // único campo `volatile string` compartido — seguro solo mientras _agentRunSemaphore era
        // GLOBAL (nunca más de una corrida de agente activa a la vez). Con el semáforo por objeto de
        // la Tarea 3, dos agentes sobre objetos DISTINTOS corren en paralelo de verdad; con un único
        // campo, el `finally` del agente que termina primero ponía `null` de forma GLOBAL y apagaba el
        // freno para el agente que seguía corriendo sobre otro objeto (una llamada de escritura en vivo
        // de ese agente pasaba sin filtro). AsyncLocal/ThreadLocal no sirven acá: la llamada de
        // escritura en vivo llega por una conexión HTTP nueva del proceso opencode-serve dedicado a
        // agentes (_agentLlmClient, compartido por TODAS las corridas de agente) hacia el ÚNICO
        // McpHttpServer del Coordinator — no hay ninguna relación de hilo/tarea entre el hilo que
        // arrancó RunAgentCore y el hilo del HttpListener que atiende esa llamada entrante. La clave
        // por objeto sí es correcta: el semáforo por objeto (Tarea 3) garantiza que nunca hay más de
        // un agente activo sobre el MISMO objeto a la vez, así que cada entrada del diccionario
        // pertenece a una única corrida en todo momento; agente A (objeto X) y agente B (objeto Y) usan
        // claves distintas y no se pisan. Las escrituras de chat interactivo sobre objetos SIN agente
        // corriendo no matchean ninguna clave y no se ven afectadas.
        private readonly ConcurrentDictionary<string, string> _activeBackgroundAgentByObject =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Tools que un agente de fondo puede llamar EN VIVO sin que sea código activo: suggest_code_hunks
        // (siempre inerte, controlado aparte) más las de no-código ya consideradas seguras en
        // AgentWriteTools. Cualquier otra tool de escritura (set_part_content, add_rule, add_event,
        // delete_object, rename_object, etc.) se rechaza mientras haya un agente corriendo.
        private static readonly HashSet<string> AgentLiveSafeNonCodeTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "add_variable", "add_sdt_variable", "create_object"
        };

        // ── Anti-doble-disparo simétrico en el chokepoint (corrida 2026-07-23_210727,
        // ver 03_arquitecto_specs.json §anti_doble_disparo) ──────────────────────────
        // Clave "AgentKeyOf(objType,objName)::trigger" → unix ms del último disparo real
        // que pasó por TriggerAgents. A diferencia de _agentSelfAppliedGuard (que protege
        // contra el auto-disparo de UN agente sobre su propio Save), esta guarda es
        // SIMÉTRICA y cubre cualquier par de caminos que puedan reportar el MISMO cambio
        // real casi al mismo tiempo (ej. un import que además dispara AfterSaveDocument
        // sobre un objeto abierto en el editor). Ventana corta: alcanza para el solape
        // casi-instantáneo de un mismo cambio, sin suprimir dos disparos legítimos del
        // mismo objeto+trigger separados por más tiempo (ver justificación en el spec).
        private readonly Dictionary<string, long> _recentTriggerDedup =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        private const long RecentTriggerDedupWindowMs = 8000;

        // true si ESTE MISMO (objType,objName,trigger) ya disparó dentro de la ventana —
        // en ese caso, de paso NO actualiza el timestamp (para no extender la ventana
        // indefinidamente si algo reintenta en bucle). Si no había disparo reciente,
        // registra el disparo actual y devuelve false (dispara normal).
        private bool ShouldSuppressDuplicateTrigger(AgentTrigger trigger, string objType, string objName)
        {
            var key = AgentKeyOf(objType, objName) + "::" + trigger;
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_agentStateLock)
            {
                // Purga perezosa de entradas vencidas — mantiene el diccionario chico sin
                // necesidad de un timer/hilo de fondo dedicado.
                if (_recentTriggerDedup.Count > 0)
                {
                    var expired = _recentTriggerDedup
                        .Where(kv => nowMs - kv.Value > RecentTriggerDedupWindowMs)
                        .Select(kv => kv.Key)
                        .ToList();
                    foreach (var k in expired) _recentTriggerDedup.Remove(k);
                }

                if (_recentTriggerDedup.TryGetValue(key, out var lastMs) && (nowMs - lastMs) <= RecentTriggerDedupWindowMs)
                    return true;

                _recentTriggerDedup[key] = nowMs;
                return false;
            }
        }

        private EventHandler<DocumentEventArgs> _onAgentAfterOpen;
        private EventHandler<DocumentCancelEventArgs> _onAgentBeforeSave;
        private EventHandler<DocumentEventArgs> _onAgentAfterSave;

        // Llamado desde Start(), una vez conocido gxBrainDir. Carga los agentes y se suscribe a los
        // eventos del IDE una sola vez por instancia de coordinator (se desuscribe en Stop()).
        private void InitAgentEngine(string gxBrainDir)
        {
            _appliedHashesFilePath = Path.Combine(gxBrainDir, "agent_applied_hashes.json");
            try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), gxBrainDir); }
            catch (Exception ex) { Log.Warn("[GxBrain] InitAgentEngine (AgentLoader): " + ex.Message); }

            LoadAgentAppliedHashes();

            try
            {
                var docMgr = UIServices.DocumentManager;
                if (docMgr == null)
                {
                    Log.Warn("[GxBrain] InitAgentEngine: DocumentManager no disponible — triggers on_open/on_modify(manual) deshabilitados esta sesión.");
                    return;
                }

                _onAgentAfterOpen  = (s, e) => SafeHandleAfterOpen(e);
                _onAgentBeforeSave = (s, e) => SafeHandleBeforeSave(e);
                _onAgentAfterSave  = (s, e) => SafeHandleAfterSave(e);

                docMgr.AfterOpenDocument  += _onAgentAfterOpen;
                docMgr.BeforeSaveDocument += _onAgentBeforeSave;
                docMgr.AfterSaveDocument  += _onAgentAfterSave;
                Log.Info("[GxBrain] Motor de agentes: suscripto a AfterOpenDocument/BeforeSaveDocument/AfterSaveDocument.");
            }
            catch (Exception ex) { Log.Warn("[GxBrain] InitAgentEngine (eventos DocumentManager): " + ex.Message); }

            // Enganche del camino de import (ver GxBrainCoordinator.AgentImportHook.cs).
            // BLOQUEADO por ahora — no verificado, ver el comentario de cabecera de ese
            // archivo y 04_backend_report.md de esta corrida. InitAgentImportHook() es
            // hoy un no-op defensivo: no rompe nada, deja documentado el motivo.
            try { InitAgentImportHook(); }
            catch (Exception ex) { Log.Warn("[GxBrain] InitAgentEngine (InitAgentImportHook): " + ex.Message); }
        }

        private void DisposeAgentEngine()
        {
            try
            {
                var docMgr = UIServices.DocumentManager;
                if (docMgr != null)
                {
                    if (_onAgentAfterOpen  != null) docMgr.AfterOpenDocument  -= _onAgentAfterOpen;
                    if (_onAgentBeforeSave != null) docMgr.BeforeSaveDocument -= _onAgentBeforeSave;
                    if (_onAgentAfterSave  != null) docMgr.AfterSaveDocument  -= _onAgentAfterSave;
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] DisposeAgentEngine: " + ex.Message); }
            _onAgentAfterOpen = null; _onAgentBeforeSave = null; _onAgentAfterSave = null;

            try { DisposeAgentImportHook(); }
            catch (Exception ex) { Log.Warn("[GxBrain] DisposeAgentEngine (DisposeAgentImportHook): " + ex.Message); }

            _agentLoader = null;
        }

        private static string AgentKeyOf(string objType, string objName) => (objType ?? "") + "::" + (objName ?? "");

        private string GetPlanObjectStateLine(string objType, string objName)
        {
            var key = AgentKeyOf(objType, objName);
            if (PlanObjectActions.TryGetValue(key, out var action))
                return $"ESTADO EN ESTE PLAN: {action.ToUpperInvariant()} (este objeto fue {action} en el plan que acaba de terminar — aunque check_object_exists devuelva true, es NUEVO para este plan).\n";
            return "";
        }

        // true si YA se avisó "nada nuevo" para este agente+objeto desde la última modificación real
        // (y de paso lo marca como avisado, para que la próxima llamada dé false hasta el próximo
        // cambio real). Uso: if (YaAvisadoSinNovedad(...)) return; en vez de postear de nuevo.
        private bool YaAvisadoSinNovedad(string objType, string objName, string agentName)
        {
            var objKey = AgentKeyOf(objType, objName);
            lock (_agentStateLock)
            {
                if (!_agentNoChangeNotified.TryGetValue(objKey, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _agentNoChangeNotified[objKey] = set;
                }
                if (set.Contains(agentName)) return true;
                set.Add(agentName);
                return false;
            }
        }

        private void LimpiarAvisosSinNovedad(string objType, string objName)
        {
            var objKey = AgentKeyOf(objType, objName);
            lock (_agentStateLock) { _agentNoChangeNotified.Remove(objKey); }
        }

        // Calcula un hash determinístico de un plan (solo tools + parámetros clave de identidad).
        // Dos planes que harían exactamente lo mismo sobre el mismo objeto producen el mismo hash.
        private static string ComputePlanHash(List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return null;
            var sb = new System.Text.StringBuilder();
            foreach (var a in actions.OrderBy(x => x?.Tool ?? ""))
            {
                if (a?.Tool == null) continue;
                sb.Append(a.Tool);
                if (a.Parameters != null)
                {
                    foreach (var key in new[] { "objectName", "objectType", "attributeName", "variableName", "partName", "ruleText", "eventCode" })
                    {
                        if (a.Parameters.TryGetValue(key, out var v) && v != null)
                            sb.Append('|').Append(key).Append('=').Append(v);
                    }
                }
                sb.Append(';');
            }
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
                return Convert.ToBase64String(hash);
            }
        }

        // Invalida los hashes de plan aplicado para un objeto: cualquier agente deberá
        // re-evaluar este objeto la próxima vez que se dispare (porque cambió de verdad).
        private void ClearAgentAppliedHashesForObject(string objType, string objName)
        {
            var suffix = "::" + AgentKeyOf(objType, objName);
            var removed = false;
            foreach (var kv in _agentAppliedPlanHashes)
            {
                if (kv.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    _agentAppliedPlanHashes.TryRemove(kv.Key, out _);
                    removed = true;
                }
            }
            if (removed)
                Task.Run(() => SaveAgentAppliedHashes());
        }

        // Accesible para Approve.cs / Plan.Apply.cs que necesitan invalidar hashes
        // cuando un plan DE CHAT (no un agente) modifica objetos.
        internal void InvalidateAgentPlanHashes(List<ToolCallEntry> actions)
        {
            if (actions == null) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                a.Parameters.TryGetValue("objectName", out var n);
                a.Parameters.TryGetValue("objectType", out var t);
                if (n == null) continue;
                var key = AgentKeyOf(t?.ToString(), n.ToString());
                if (seen.Add(key))
                    ClearAgentAppliedHashesForObject(t?.ToString(), n.ToString());
            }
        }

        // ── on_open ───────────────────────────────────────────────────────────

        private void SafeHandleAfterOpen(DocumentEventArgs e)
        {
            try
            {
                var doc = e?.Document;
                var kbObj = doc?.Object;
                if (doc == null || kbObj == null) return;
                var objType = kbObj.TypeDescriptor?.Name ?? kbObj.Type.ToString();
                var objName = kbObj.Name;
                var key = AgentKeyOf(objType, objName);

                bool isGenuineOpen;
                bool suppressed;
                lock (_agentStateLock)
                {
                    // Genuino si NO había una instancia registrada para esta clave, o si la
                    // instancia registrada es DISTINTA a la de este evento (= se cerró y se volvió
                    // a abrir). Si es la MISMA instancia, es un refresh/refoco de la pestaña que ya
                    // estaba abierta — no dispara.
                    isGenuineOpen = !(_agentOpenDoc.TryGetValue(key, out var known) && ReferenceEquals(known, doc));
                    _agentOpenDoc[key] = doc;
                    suppressed = _suppressNextOnOpen.Remove(key);
                }
                if (!isGenuineOpen) return; // refresh/refoco de un objeto ya abierto — no dispara
                if (suppressed)
                {
                    // Reapertura programática de GxBrain (TryOpenAffectedObjects, refresco tras
                    // aplicar un plan) — es genuina a nivel SDK pero no la disparó el usuario. Se
                    // registra igual en _agentOpenDoc (arriba) para que la PRÓXIMA reapertura real
                    // del usuario se detecte bien, pero no dispara agentes.
                    Log.Info($"[GxBrain] SafeHandleAfterOpen: reapertura propia de {objType}:{objName} (refresco tras aplicar un plan) — no dispara on_open.");
                    return;
                }

                TriggerAgents(AgentTrigger.OnOpen, objName, objType);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SafeHandleAfterOpen: " + ex.Message); }
        }

        // ── on_modify (camino manual: editar a mano + grabar en el IDE) ─────────

        private void SafeHandleBeforeSave(DocumentCancelEventArgs e)
        {
            try
            {
                var doc = e?.Document;
                if (doc?.Object == null) return;
                var key = AgentKeyOf(doc.Object.TypeDescriptor?.Name ?? doc.Object.Type.ToString(), doc.Object.Name);
                lock (_agentStateLock) { _agentDirtyBeforeSave[key] = doc.Dirty; }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SafeHandleBeforeSave: " + ex.Message); }
        }

        private void SafeHandleAfterSave(DocumentEventArgs e)
        {
            try
            {
                var kbObj = e?.Document?.Object;
                if (kbObj == null) return;
                var objType = kbObj.TypeDescriptor?.Name ?? kbObj.Type.ToString();
                var objName = kbObj.Name;
                var key = AgentKeyOf(objType, objName);

                bool wasDirty;
                lock (_agentStateLock)
                {
                    wasDirty = _agentDirtyBeforeSave.TryGetValue(key, out var d) && d;
                    _agentDirtyBeforeSave.Remove(key);
                }
                if (!wasDirty) return; // guardado sin cambios reales — no dispara on_modify

                LimpiarAvisosSinNovedad(objType, objName);
                ClearAgentAppliedHashesForObject(objType, objName);
                TriggerAgents(AgentTrigger.OnModify, objName, objType);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SafeHandleAfterSave: " + ex.Message); }
        }

        // ── on_create / on_modify (camino GxBrain: plan de agente o chat aplicado) ───────────────
        // Llamado desde GxBrainCoordinator.Plan.Apply.cs justo después de TryOpenAffectedObjects,
        // con las MISMAS actions que ExecutionEngine acaba de ejecutar con éxito. Determina, POR
        // OBJETO (no por el plan completo), si ese objeto puntual se creó en este mismo plan
        // (on_create) o ya existía y se modificó (on_modify) — un plan mixto que crea X y modifica
        // Y de paso no debe disparar on_create para Y.
        private void TriggerAgentsForAppliedActions(List<ToolCallEntry> actions)
        {
            if (_agentLoader == null || actions == null || actions.Count == 0) return;

            var createdInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (!string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null)
                {
                    a.Parameters.TryGetValue("objectType", out var t);
                    createdInPlan.Add(AgentKeyOf(t?.ToString(), n.ToString()));
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                a.Parameters.TryGetValue("objectName", out var objNameObj);
                a.Parameters.TryGetValue("objectType", out var objTypeObj);
                var objName = objNameObj?.ToString();
                var objType = objTypeObj?.ToString();
                if (string.IsNullOrWhiteSpace(objName)) continue;
                var key = AgentKeyOf(objType, objName);
                if (!seen.Add(key)) continue;

                var trigger = createdInPlan.Contains(key) ? AgentTrigger.OnCreate : AgentTrigger.OnModify;
                LimpiarAvisosSinNovedad(objType, objName);
                TriggerAgents(trigger, objName, objType);
            }
        }

        // ── Motor común: buscar agentes que matcheen y correrlos ────────────────

        private void TriggerAgents(AgentTrigger trigger, string objName, string objType)
        {
            if (_agentLoader == null) return;

            // Pedido explícito del usuario (2026-07-29): ningún agente dispara hasta que el usuario
            // hizo clic en "Iniciar chat" para esta sesión — antes el motor corría igual (llamaba al
            // LLM, aplicaba cambios si commented:false) aunque la parte visual estuviera oculta.
            if (!_chatStartedForAgents)
            {
                Log.Info($"[GxBrain] TriggerAgents: {trigger} sobre {objType}:{objName} descartado — el chat todavía no se inició en esta sesión.");
                return;
            }

            // Guarda de dedup simétrica (corrida 2026-07-23_210727): si este MISMO
            // (objeto, trigger) ya disparó hace menos de RecentTriggerDedupWindowMs por
            // CUALQUIER camino (editor, plan de GxBrain, o — a futuro — import), se
            // descarta este segundo disparo. Protege a los tres caminos por igual, sin
            // tocar su lógica individual.
            if (ShouldSuppressDuplicateTrigger(trigger, objType, objName))
            {
                Log.Info($"[GxBrain] TriggerAgents: {trigger} sobre {objType}:{objName} descartado — ya se disparó un {trigger} idéntico hace menos de {RecentTriggerDedupWindowMs}ms (dedup).");
                return;
            }

            IReadOnlyList<AgentDefinition> agents;
            try { agents = _agentLoader.GetAgentsFor(trigger, objType); }
            catch (Exception ex) { Log.Warn("[GxBrain] TriggerAgents.GetAgentsFor: " + ex.Message); return; }
            if (agents == null || agents.Count == 0) return;

            var needsValidation = agents
                .Where(a => !a.HasGxBrainMarker && (a.DeclaredTools == null || a.DeclaredTools.Count == 0))
                .ToList();
            foreach (var a in needsValidation)
            {
                ValidateAgentTools(a);
                try { agents = _agentLoader.GetAgentsFor(trigger, objType); }
                catch { agents = null; break; }
                if (agents == null || agents.Count == 0) return;
            }

            agents = SortByDependsOn(agents);

            // Tanda de esta corrida de TriggerAgents: agentes que efectivamente van a correr sobre
            // este objeto (ya descontando deshabilitados y freno anti-bucle). Se registra ANTES de
            // despachar — sea que corran ya mismo o queden diferidos por el semáforo por objeto —
            // para que PlanObjectActions[objKey] recién se limpie cuando el ÚLTIMO de ellos termine.
            var runnable = agents.Where(a => IsAgentEnabled(a.Name) && !ShouldSkipSelfRetrigger(a.Name, objType, objName)).ToList();
            foreach (var a in agents)
            {
                if (!IsAgentEnabled(a.Name))
                    Log.Info($"[GxBrain] Agente '{a.Name}': deshabilitado (/agent off) — no se dispara sobre {objType}:{objName}.");
                else if (ShouldSkipSelfRetrigger(a.Name, objType, objName))
                    Log.Info($"[GxBrain] Agente '{a.Name}': se salta el re-disparo {trigger} inmediato sobre {objType}:{objName} causado por su propio Save (freno anti-bucle).");
            }

            var objKeyForBatch = AgentKeyOf(objType, objName);
            if (runnable.Count == 0)
            {
                // Nadie va a consultar la marca de "es nuevo" para este objeto — nada que esperar.
                PlanObjectActions.TryRemove(objKeyForBatch, out _);
            }
            else
            {
                _pendingPlanStateConsumers.AddOrUpdate(objKeyForBatch, runnable.Count, (_, old) => old + runnable.Count);
            }

            var completionSources = new Dictionary<string, TaskCompletionSource<bool>>(StringComparer.OrdinalIgnoreCase);

            foreach (var agent in runnable)
            {
                if (!_coord.TryDispatchAgent(agent, objType, objName))
                    continue;

                var captured = agent;
                var tcs = new TaskCompletionSource<bool>();
                completionSources[captured.Name] = tcs;
                Task.Run(async () =>
                {
                    try
                    {
                        if (captured.DependsOn != null && captured.DependsOn.Count > 0)
                        {
                            foreach (var dep in captured.DependsOn)
                            {
                                if (completionSources.TryGetValue(dep, out var depTcs))
                                    await depTcs.Task;
                            }
                        }
                        RunAgent(captured, objName, objType);
                    }
                    catch (Exception ex) { Log.Error($"[GxBrain] Agente '{captured.Name}' falló ejecutando sobre {objType}:{objName}.", ex); }
                    finally { tcs.TrySetResult(true); }
                });
            }
        }

        private static IReadOnlyList<AgentDefinition> SortByDependsOn(IReadOnlyList<AgentDefinition> agents)
        {
            if (agents == null || agents.Count <= 1) return agents;
            var hasDeps = agents.Any(a => a.DependsOn != null && a.DependsOn.Count > 0);
            if (!hasDeps) return agents;

            var nameIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < agents.Count; i++) nameIndex[agents[i].Name] = i;

            var sorted = new List<AgentDefinition>(agents);
            sorted.Sort((a, b) =>
            {
                var aDependsOnB = a.DependsOn != null && a.DependsOn.Any(d => string.Equals(d, b.Name, StringComparison.OrdinalIgnoreCase));
                var bDependsOnA = b.DependsOn != null && b.DependsOn.Any(d => string.Equals(d, a.Name, StringComparison.OrdinalIgnoreCase));
                if (aDependsOnB && bDependsOnA) return 0;
                if (aDependsOnB) return 1;
                if (bDependsOnA) return -1;
                return 0;
            });
            return sorted.AsReadOnly();
        }

    }
}
