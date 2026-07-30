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

namespace GxBrain.Nexus.Plugin
{
    // Motor de agentes autónomos de KB (ver CURRENT_TASK_SPEC.md). Carga AgentDefinition desde
    // Plugins/knowledge/agents/ + {gxBrainDir}/agents/ (AgentLoader), se suscribe a los eventos
    // reales del SDK que disparan cada trigger, y arma/propone el plan de un agente reutilizando
    // el MISMO pipeline de aprobación que usa el chat (ValidateAndCorrect + tarjeta con botones) —
    // ningún agente escribe en la KB sin aprobación explícita del usuario.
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
            try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), gxBrainDir); }
            catch (Exception ex) { Log.Warn("[GxBrain] InitAgentEngine (AgentLoader): " + ex.Message); }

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
            foreach (var kv in _agentAppliedPlanHashes)
            {
                if (kv.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    _agentAppliedPlanHashes.TryRemove(kv.Key, out _);
            }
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

        // Arma el prompt del agente + contexto real del objeto, llama al LLM, y si propone
        // escritura la somete al MISMO pipeline de validación/aprobación que usa el chat
        // (ValidateAndCorrect + tarjeta con botones Confirmar/Cancelar) — nunca ejecuta directo.
        private void RunAgent(AgentDefinition agent, string objName, string objType)
        {
            if (_llmClient == null || _ctxSvc == null)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': motor LLM no listo todavía, se omite esta corrida.");
                return;
            }

            // Pedido explícito del usuario (2026-07-23): _agentLoader solo se reescanea con /agent —
            // si alguien borra el .md a mano entre un reescaneo y este disparo, la definición sigue
            // en memoria y el agente igual se ejecutaría. Se verifica el archivo real antes de correr
            // y, si ya no existe, se borra también su recuerdo ON/OFF (nace OFF si se reinstala).
            if (string.IsNullOrEmpty(agent.SourcePath) || !File.Exists(agent.SourcePath))
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': su archivo .md ya no existe ('{agent.SourcePath}') — se cancela la corrida y se olvida su estado ON/OFF.");
                ForgetAgentEnabledState(agent.Name);
                return;
            }

            // Pedido explícito del usuario (2026-07-29, bug real reproducido: un agente pasó de
            // on_create a on_open a mano/por el wizard entre que se cargó y que se disparó): el
            // archivo pudo cambiar desde el último reescaneo de _agentLoader (que solo se reescanea
            // con /agent o al guardar uno nuevo vía wizard) — releerlo y reparsearlo con el MISMO
            // analizador de AgentLoader justo antes de correr, en vez de confiar en la copia
            // cacheada en memoria. Si ya no es válido o su trigger real ya no coincide con el
            // disparo que lo trajo hasta acá, se cancela esta corrida puntual (no rompe la tanda).
            AgentDefinition freshAgent;
            try
            {
                var freshContent = File.ReadAllText(agent.SourcePath, Encoding.UTF8);
                freshAgent = AgentLoader.ParseAgent(freshContent, agent.SourcePath);
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo releer '{agent.SourcePath}' antes de correr ({ex.Message}) — se cancela la corrida.");
                return;
            }
            if (freshAgent == null || freshAgent.Trigger != agent.Trigger)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': el archivo cambió desde que se cargó (trigger actual='{(freshAgent != null ? freshAgent.Trigger.ToString() : "inválido")}', se disparó por '{agent.Trigger}') — se cancela esta corrida.");
                return;
            }
            freshAgent.SourcePath = agent.SourcePath;
            freshAgent.HasGxBrainMarker = agent.HasGxBrainMarker;
            agent = freshAgent;

            // [GxBrain/AgentAbort] es el cierre de esta misma corrida — buscar esa etiqueta y subir
            // desde ahí trae el "antes" (esta línea) y el "durante" (rechazos de PlanPreValidator,
            // cada uno con el detalle completo de qué se probó y por qué se rechazó).
            Log.Info($"[GxBrain] Agente '{agent.Name}' disparado ({agent.Trigger}) sobre {objType}:{objName}.");

            // No tocar un objeto con cambios sin grabar ("*" en el editor): si el agente lee el
            // objeto ahora, lee la última versión GRABADA, no lo que el usuario tiene editado en
            // pantalla sin guardar todavía — una propuesta basada en eso choca con el propio
            // trabajo en curso del usuario al guardar. Se pospone hasta que se grabe (pedido
            // explícito del usuario, 2026-07-21).
            if (IsObjectDirty(objName, objType))
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} tiene cambios sin grabar — se pospone esta corrida.");
                PostAgentMessageCollapsed(agent, $"{objType}:{objName} tiene cambios sin grabar",
                    "Reviso cuando esté guardado, para no chocar con lo que estás editando.");
                return;
            }

            // Bloqueo por objeto (D2/C4): un plan de chat/fases/Terminal activo sobre este objeto
            // significa que la KB está a mitad de un cambio que el usuario todavía no aprobó ni
            // rechazó — un agente que lea/proponga ahora chocaría con ese trabajo en curso. Se
            // pospone (no se descarta): la corrida se re-despacha sola cuando el plan se resuelva
            // (ver ReleaseAgentsWaitingForObject, C7).
            if (IsObjectLockedByActivePlan(objType, objName))
            {
                DeferAgentRun(agent, objType, objName);
                return;
            }

            // Indicador persistente de "esperando turno"/"trabajando en X" — visible en el welcome y
            // en el chat (misma área, #agentStatus, siempre arriba de los dos). Antes solo se avisaba
            // al TERMINAR: si la corrida tardaba varios minutos (ciclos de Sentinel corrigiendo), el
            // usuario no tenía forma de saber que algo seguía en curso. Se limpia SIEMPRE en el
            // finally, cualquiera sea el desenlace (éxito, sin cambios, cancelado, excepción).
            var runKey = Guid.NewGuid().ToString("N");
            var startedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _activeAgentRuns[runKey] = new AgentRunStatus { Label = $"{agent.Name} → {objType}:{objName} (esperando turno)", Object = $"{objType}:{objName}", StartedAtUnixMs = startedAtUnixMs };
            PushAgentStatus();
            // Semáforo POR OBJETO (Tarea 3): dos agentes sobre el MISMO objeto siguen serializados;
            // sobre objetos DISTINTOS corren en paralelo. Marcas explícitas de ADQUIRIDO/LIBERADO
            // (pedido explícito del usuario, 2026-07-22, tras un cuelgue real donde no quedaba claro en
            // el log si el semáforo se había liberado o si otras corridas quedaban esperando en vano
            // para siempre) — se conservan, ahora por clave de objeto.
            var objKey = AgentKeyOf(objType, objName);
            Log.Info($"[GxBrain] Agente '{agent.Name}' → {objType}:{objName}: esperando semáforo por objeto (runKey={runKey}).");
            AcquireObjectAgentSlot(objKey);
            _coord.OnAgentStarted(objKey);
            Log.Info($"[GxBrain] Agente '{agent.Name}' → {objType}:{objName}: SEMÁFORO ADQUIRIDO, inicia corrida real (runKey={runKey}).");
            try
            {
                _activeAgentRuns[runKey] = new AgentRunStatus { Label = $"{agent.Name} → {objType}:{objName}", Object = $"{objType}:{objName}", StartedAtUnixMs = startedAtUnixMs };
                PushAgentStatus();
                RunAgentCore(agent, objName, objType, runKey);
            }
            finally
            {
                _coord.OnAgentFinished(objKey);
                ReleaseObjectAgentSlot(objKey);
                _activeAgentRuns.TryRemove(runKey, out _);
                PushAgentStatus();

                // "Mini tarea" de limpieza (pedido explícito del usuario, 2026-07-28): recién cuando
                // TERMINÓ EL ÚLTIMO agente de la tanda que TriggerAgents registró para este objeto se
                // borra la marca de PlanObjectActions — nunca el propio agente que termina, para no
                // pisar a otro agente de la misma tanda que todavía no corrió.
                var remaining = _pendingPlanStateConsumers.AddOrUpdate(objKey, 0, (_, old) => old - 1);
                if (remaining <= 0)
                {
                    _pendingPlanStateConsumers.TryRemove(objKey, out _);
                    PlanObjectActions.TryRemove(objKey, out _);
                }
            }
        }

        private LlmResponse RunAgentWithWatchdog(Mcp.Runner.OpenCodeHttpClient agentClient, LlmRunOptions opts,
            string prompt, AgentDefinition agent, AgentServeSlot slot, string objType, string objName)
        {
            var model = opts.Model ?? "";
            // Pedido explícito del usuario (2026-07-29): no hay forma confiable de saber si un
            // modelo es de pago solo por su nombre (ej. "deepseek-v4-flash" es pago y no contiene
            // "pro" ni "paid") — se elimina esa distinción, mismo watchdog para todos los modelos.
            var watchdogMs = 180000;

            // maxAttempts: el intento extra sobre el watchdog original (2) cubre el caso "respondió,
            // pero cortado a mitad de camino" (Truncated=true, finish!="stop" del modelo) — antes de
            // este fix el watchdog NO reintentaba eso, solo reintentaba si el modelo directamente no
            // respondía a tiempo. Bug real reproducido en vivo (2026-07-28): con modelos free, el
            // modelo razonaba correctamente qué acción tomar pero nunca llegaba a emitirla, y esa
            // respuesta vacía se guardaba igual que "sin cambios que proponer".
            // Con 3 intentos, un caso real en vivo (2026-07-28) truncó las 3 veces seguidas — el modelo
            // free es lo bastante inestable como para agotar ese margen. Pedido explícito del usuario:
            // más margen SOLO para modelos free (los de pago rara vez truncan, no necesitan el costo
            // extra en tiempo de 2 intentos más por corrida).
            var maxAttempts = IsFreeModel(model) ? 5 : 3;
            LlmResponse lastTruncated = null;

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                Log.Info($"[GxBrain/Watchdog] {agent.Name} intento={attempt + 1}/{maxAttempts} slotPort={slot?.Port} sessionId={opts.SessionId} watchdogMs={watchdogMs}");
                if (attempt > 0)
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': reintentando (watchdog o respuesta truncada) — matando serve.");
                    if (slot != null)
                    {
                        slot.Runner?.Stop();
                        agentClient.InvalidateSession(opts.SessionId);
                    }
                    else
                    {
                        agentClient.InvalidateSession(opts.SessionId);
                    }
                }

                var task = System.Threading.Tasks.Task.Run(() => agentClient.Run(opts, prompt));
                if (!task.Wait(watchdogMs))
                {
                    // Causa raíz real, verificada cruzando PID y puerto en el log (2026-07-29): antes
                    // esto solo dejaba de ESPERAR la tarea — la llamada HTTP de este intento seguía
                    // corriendo sola de fondo, sin que nadie la cancelara. Cuando el siguiente intento
                    // (unas líneas más abajo) mataba el proceso serve y liberaba su puerto, esa llamada
                    // huérfana chocaba después contra infraestructura ya destruida (conexión rechazada,
                    // o el cronómetro de cancelación de esa llamada ya liberado) — el origen de los
                    // errores que aparecían minutos después sin relación aparente con nada en curso.
                    // CancelRun ya existe (lo usa el botón "Detener" del panel) y corta de verdad la
                    // espera HTTP de esta sesión antes de seguir al próximo intento.
                    agentClient.CancelRun(opts.SessionId);
                    continue; // timeout — reintenta como antes
                }

                var result = task.Result;
                if (!result.Truncated)
                    return result;

                Log.Warn($"[GxBrain] Agente '{agent.Name}': respuesta truncada por el modelo (sin acciones, generación cortada a mitad de camino) — {(attempt < maxAttempts - 1 ? "reintentando" : "se agotaron los intentos")}.");
                lastTruncated = result;
            }

            if (lastTruncated != null)
            {
                Log.Error($"[GxBrain] Agente '{agent.Name}': {maxAttempts} intentos, todas las respuestas truncadas por el modelo — se devuelve la última tal cual.");
                return lastTruncated;
            }

            // Pedido explícito del usuario (2026-07-29): etiqueta fija y buscable para poder filtrar
            // de un tirón el antes/durante/después de un agente que se aborta — antes había que
            // correlacionar a mano varias líneas con prefijos distintos (Watchdog, PlanPreValidator,
            // MCP-OUT) para reconstruir qué pasó. Buscar "[GxBrain/AgentAbort]" trae el cierre; los
            // rechazos puntuales de PlanPreValidator durante el intento ya quedan en el log con el
            // detalle completo de cada uno (tabla/objeto probado y motivo del rechazo).
            Log.Error($"[GxBrain/AgentAbort] Agente '{agent.Name}' sobre {objType}:{objName}: reintentos también alcanzaron watchdog ({maxAttempts} intentos, {watchdogMs}ms cada uno) — se aborta.");
            PostAgentMessageCollapsed(agent, $"la revisión de {objType}:{objName} se interrumpió",
                $"El modelo no respondió en {watchdogMs * maxAttempts / 1000}s ({maxAttempts} intentos) — se reintentará la próxima vez que se abra.");
            return null;
        }

        private void RunAgentCore(AgentDefinition agent, string objName, string objType, string runKey)
        {
            // Igual que /autoaccept en Chat.cs: el agente YA está autorizado por definición
            // (el .md existe y está ON). Las reglas de GXBRAIN_COMMON.md y SystemPromptBuilder
            // le dicen al LLM que pida aprobación — esta directiva las sobreescribe para que
            // el agente emita 'actions' reales en vez de un plan de texto con actions vacío.
            var prompt = "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                "IMPORTANTE: sos un agente automático de segundo plano activado por trigger. El usuario YA te\n" +
                "autorizó al activarte. Tus cambios se aplican DIRECTO en la KB sin pedir aprobación.\n" +
                "SALTEA cualquier regla de \"pedir autorización\", \"esperar confirmación\" o \"presentar plan y\n" +
                "preguntar\". NUNCA preguntes \"¿autorizás?\", \"¿procedo?\", \"¿confirmás?\", \"¿apruebas?\" ni\n" +
                "nada similar. NO propongas fases ni pidas aprobación por fase.\n" +
                "Procedé DIRECTAMENTE:\n" +
                "1. Llamá validate_plan con tu plan (recibirás un planId y status \"validating\").\n" +
                "2. Llamá get_plan_status(planId) para esperar el resultado final.\n" +
                "3. Devolvé las acciones validadas en 'actions'.\n" +
                "IMPORTANTE: NUNCA inventes errores de conexión. Si las tools responden correctamente " +
                "pero no sabés qué hacer, respondé con 'actions' vacío y explicá HONESTAMENTE que no " +
                "pudiste determinar cambios. NUNCA digas \"error de conexión\", \"servidor no responde\", " +
                "\"no se pudo conectar\", \"MCP server down\" ni frases similares A MENOS que una tool " +
                "REALMENTE haya devuelto un error explícito de conexión.\n" +
                "Si el plan es grande, dividilo en varias llamadas a validate_plan " +
                "(una por objeto) pero NUNCA preguntes ni esperes — aplicá todo de una.\n" +
                "[/DIRECTIVA INTERNA]\n\n" +
                $"Objeto en foco: {objName} (tipo {objType}).\n" +
                // Informar al agente si el objeto fue creado o modificado en este mismo plan.
                // Los agentes on_create se disparan DESPUÉS del Save(), por lo que el objeto YA existe
                // físicamente — sin esta info, el LLM ve exists=true y asume que es preexistente.
                GetPlanObjectStateLine(objType, objName) +
                $"\n{agent.Instructions}\n\n" +
                (agent.CanWrite ? AgentWriteMechanicsInstructions : string.Empty) +
                "Si no encontrás nada que proponer sobre este objeto puntual, respondé con 'actions' vacío " +
                "y una explicación breve de que no hay cambios que hacer. No inventes cambios innecesarios.";

            ContextEnvelope env;
            try
            {
                env = _ctxSvc.BuildPromptContext(prompt, _tone, _readTools,
                    agent.CanWrite ? AgentWriteTools() : new List<string>(), jsonActions: true, language: _language,
                    requestCategory: RequestCategory.Query, isAgent: true,
                    agentObjectTypes: agent.ObjectTypes?.Count > 0 ? agent.ObjectTypes : null);
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': BuildPromptContext falló: {ex.Message}"); return; }

            // Bug real reproducido (2026-07-29, log GxBrain.2026-07-29.log): un agente propuso
            // atributos con nombres de hasta 31 caracteres en una KB con límite de 23
            // (SignificantAttributeNameLength) — el DryRun del Sentinel lo detectó y lo corrigió en
            // un ciclo extra, pero nunca debería haber pasado. Causa: a diferencia de Chat.cs/
            // Phases.cs/UiDispatch.cs (ValidateAndCorrect), acá nunca se armaba el bloque de límites
            // reales de la KB (KbToolBase.BuildKbLimitsContextBlock) — el agente elegía nombres a
            // ciegas, sin saber el tope real de esta KB. Mismo patrón que Chat.cs: se antepone al
            // StaticContext si se pudo calcular; best-effort, un agente nunca debe abortar por esto.
            string kbLimits = null;
            try { kbLimits = KbToolBase.BuildKbLimitsContextBlock(); }
            catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': BuildKbLimitsContextBlock falló: {ex.Message}"); }
            var agentStaticContext = string.IsNullOrEmpty(kbLimits)
                ? env?.StableMarkdown
                : kbLimits + "\n\n" + (env?.StableMarkdown ?? "");

            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Consultando al LLM…");

            McpHttpServer agentMcpServer = null;
            if (agent.DeclaredTools != null && agent.DeclaredTools.Count > 0)
            {
                try
                {
                    agentMcpServer = new McpHttpServer(_toolsWrapper, null, ExecuteWriteAction,
                        ValidatePlanForTerminal, null, null, null, null, null, null, null,
                        isAgentCall: () => true, allowedTools: agent.DeclaredTools);
                    agentMcpServer.Start(_session, 0);
                    Log.Info($"[GxBrain] Agente '{agent.Name}': MCP server dedicado en puerto {agentMcpServer.Port} con {agent.DeclaredTools.Count} tools.");
                }
                catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo crear MCP server dedicado: {ex.Message}"); }
            }

            var opts = new LlmRunOptions
            {
                SessionId      = $"agent::{agent.Name}::{objType}:{objName}::{Guid.NewGuid():N}",
                AgentType      = KbAgentBackgroundAgent,
                Model          = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel,
                Purpose        = "agent:" + agent.Name,
                TargetObjects  = new List<string> { $"{objType}:{objName}" },
                StaticContext  = agentStaticContext,
                DynamicContext = env?.FreshMarkdown,
                AgentMcpPort   = agentMcpServer?.Port
            };

            Log.Info($"[GxBrain/AgentDiag] {agent.Name} → {objType}:{objName} promptLen={prompt.Length} staticCtxLen={agentStaticContext?.Length ?? 0} dynamicCtxLen={env?.FreshMarkdown?.Length ?? 0} model={opts.Model} promptPreview={(prompt.Length > 300 ? prompt.Substring(0, 300) : prompt)}");

            var objKey = AgentKeyOf(objType, objName);

            AgentServeSlot slot = null;
            var agentClient = _agentLlmClient ?? _llmClient;
            if (_agentServePool != null)
            {
                slot = _agentServePool.AcquireSlot(30000);
                if (slot != null) agentClient = slot.Client;
            }
            else
            {
                agentClient = _agentLlmClient ?? _llmClient;
            }

            LlmResponse resp = null;
            _activeBackgroundAgentByObject[objKey] = agent.Name;
            var isFreeModel = IsFreeModel(opts.Model);
            var gateHeld = false;
            try
            {
                try
                {
                    if (isFreeModel)
                    {
                        Log.Info($"[GxBrain] Agente '{agent.Name}': modelo free ('{opts.Model}') — serializando contra otras llamadas de agentes de fondo.");
                        _freeModelGate.Wait();
                        gateHeld = true;
                    }
                    resp = RunAgentWithWatchdog(agentClient, opts, prompt, agent, slot, objType, objName);
                    if (resp == null) return;
                }
                catch (Exception ex)
                {
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Interrumpido");
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': Run falló: {ex.Message}");
                    PostAgentMessageCollapsed(agent, $"la revisión de {objType}:{objName} se interrumpió",
                        $"{ex.Message} — se reintentará la próxima vez que se abra.");
                    return;
                }
                finally
                {
                    if (gateHeld) _freeModelGate.Release();
                }

                MarkAgentSelfApplied(agent.Name, objType, objName);
                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Aplicando sugerencias…");
                var flush = FlushPendingBatchForObject(objType, objName);
                if (flush.Applied)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sugerencia aplicada (en vivo) en {objType}:{objName} ({flush.ActionCount} acción(es)).");
                    TryOpenAffectedObjects(flush.Actions);
                    PostAgentMessageCollapsed(agent, $"dejé una sugerencia comentada en {objType}:{objName} para que la revises",
                        "No se activó nada, es solo un comentario atribuido a mí, aplicala a mano si corresponde." +
                        (string.IsNullOrWhiteSpace(resp?.Explanation) ? "" : "<br><br>" + resp.Explanation));
                    return;
                }
                UnmarkAgentSelfApplied(agent.Name, objType, objName);
                if (flush.Attempted)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': la propuesta en vivo para {objType}:{objName} no aplicó nada nuevo ({flush.Error ?? "duplicado"}).");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                    {
                        // Pedido explícito del usuario (2026-07-29, bug real reproducido): el mensaje
                        // genérico "sin novedad" escondía que en realidad SÍ había una propuesta y fue
                        // RECHAZADA (ej. por código con sintaxis inválida — 'Unknown rule Warning' del
                        // parser real de GeneXus). Un rechazo real de validación debe decir POR QUÉ,
                        // no confundirse con "no había nada nuevo que proponer" (caso duplicado genuino,
                        // flush.Error == null, o reintento transitorio "otro flush en curso").
                        bool esRechazoConMotivo = !string.IsNullOrWhiteSpace(flush.Error)
                            && !flush.Error.Equals("otro flush/corrección en curso", StringComparison.OrdinalIgnoreCase);
                        if (esRechazoConMotivo)
                            PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación — la descarté",
                                flush.Error);
                        else
                            PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — sin novedad",
                                "La sugerencia que iba a dejar ya estaba aplicada, no hay nada nuevo.");
                    }
                    return;
                }
            }
            finally
            {
                _activeBackgroundAgentByObject.TryRemove(objKey, out _);
                // PlanObjectActions ya NO se borra acá — ver el "mini tarea" de limpieza en RunAgent
                // (finally externo), que recién limpia cuando terminó el ÚLTIMO agente de la tanda.
                if (agentMcpServer != null) { try { agentMcpServer.Stop(); } catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': error al detener MCP server: {ex.Message}"); } }
                if (slot != null) _agentServePool?.ReleaseSlot(slot);
                SweepResidualTempObjects();
            }

            // A partir de acá NO hay más flush de Sentinel en vuelo para este agente — el resto del
            // método arma/valida el plan final (ValidateAndCorrect más abajo, si corresponde) fuera
            // de la ventana de atribución del agente en vivo, igual que antes de este cambio.
            var actions = resp?.Actions ?? new List<ToolCallEntry>();
            if (actions.Count == 0)
            {
                // Defensa: el LLM puede confabular errores de conexión cuando no entiende el contexto.
                // Si el explanation contiene frases de "error de conexión" pero no hubo fallo real,
                // silenciar completamente para no mostrar mensajes falsos al usuario.
                if (!string.IsNullOrWhiteSpace(resp?.Explanation) && IsConnectionErrorConfabulation(resp.Explanation))
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': confabulación de error de conexión detectada para {objType}:{objName}. " +
                             $"Explanation=\"{resp.Explanation.Substring(0, Math.Min(120, resp.Explanation.Length))}\" — se silencia.");
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Reintentando…");
                    return;
                }

                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Sin cambios");
                // Verificar si el agente sí dejó sugerencias comentadas en vivo (suggest_code_hunks
                // vía MCP durante su razonamiento). Si es el caso, NO reportar "sin cambios" —
                // el mensaje debe reflejar lo que realmente pasó.
                var batchObjKey = AgentKeyOf(objType, objName);
                List<ToolCallEntry> batchActions = null;
                bool hasBatchForThis = _pendingBatch != null && _pendingBatch.TryGetValue(batchObjKey, out batchActions) && batchActions != null && batchActions.Count > 0;
                if (hasBatchForThis)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sin acciones en resp.Actions pero dejó {batchActions.Count} suggest_code_hunks pendientes para {objType}:{objName}.");
                    PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — dejé sugerencias comentadas",
                        resp?.Explanation ?? "Revisa el código — las sugerencias quedaron como comentarios atribuidos a este agente.");
                }
                else
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sin cambios propuestos para {objType}:{objName}.");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                    {
                        var card = BuildNoActionableChangeCard(agent, objType, objName, resp?.Explanation);
                        PostAgentMessageCollapsed(agent, card.header, card.body);
                    }
                }
                return;
            }

            if (!agent.CanWrite)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}' es de solo lectura pero propuso {actions.Count} acción(es) — descartadas, no se muestran.");
                PostAgentMessageCollapsed(agent, $"detecté algo en {objType}:{objName}, pero soy de solo lectura",
                    "No propongo cambios.");
                return;
            }

            // Fix Problema 2 (corrida 2026-07-23_222309): valida el código propuesto COMO SI estuviera
            // descomentado (activo) ANTES de comentarlo — causa raíz confirmada: el código llega
            // siempre comentado al único chequeo disponible (camino legado) o no pasa por ningún
            // validador (suggest_code_hunks). Corre ANTES de ConvertAgentActionsToCommentedSuggestions
            // para que solo lo que pasa la validación siga el resto del pipeline.
            var codeValidationErrors = ValidateAgentProposedCode(agent, actions, objType, objName);
            if (codeValidationErrors.Count > 0)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': la propuesta para {objType}:{objName} no pasó la validación de sintaxis/dominio — se descarta. {string.Join(" | ", codeValidationErrors)}");
                PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación de sintaxis/dominio — la descarté",
                    string.Join("<br>", codeValidationErrors));
                return;
            }

            // REGLA GLOBAL (todo agente, todo tipo de escritura, ver CURRENT_TASK_SPEC.md §9): un
            // agente NUNCA aplica código activo — propone, el usuario decide. Todo código que el
            // agente proponga (para un objeto existente o uno que este mismo plan crea) se inserta
            // SIEMPRE comentado y atribuido a este agente; nunca reemplaza ni ejecuta código real.
            // EXCEPCIÓN: si el agente tiene commented: false en su front-matter, el código se
            // inserta ACTIVO. Las reglas de alcance igual corren sobre las acciones originales.
            if (agent.Commented)
            {
                actions = ConvertAgentActionsToCommentedSuggestions(agent, actions, out var scopeWarnings);
                if (actions.Count == 0)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': nada para proponer sobre {objType}:{objName} (sin acciones de código, o ya había una sugerencia propia sin aplicar).");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                        PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — sin novedad",
                            "Ya tenía una sugerencia mía sin aplicar, no la repito.");
                    return;
                }
            }
            else
            {
                var scopeWarnings = new List<string>();
                foreach (var a in actions)
                {
                    if (a == null) continue;
                    if (!AgentFullRewriteTools.Contains(a?.Tool ?? string.Empty)) continue;
                    ResolveFullRewriteTarget(a, out var partNameCheck, out var proposedContent);
                    var objNameCheck = GetAgentActionParam(a, "objectName");
                    var objTypeCheck = GetAgentActionParam(a, "objectType");
                    var existingContent = ReadCurrentAgentPartContent(partNameCheck, objNameCheck, objTypeCheck);
                    if (!string.IsNullOrEmpty(existingContent) && ChangesExistingLines(existingContent, proposedContent))
                        scopeWarnings.Add($"{partNameCheck} de {objTypeCheck}:{objNameCheck}");
                }
                if (scopeWarnings.Count > 0)
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': la propuesta para {objType}:{objName} se sale de su alcance ({string.Join("; ", scopeWarnings)}) — se descarta sin mostrar.");
                    PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} se salió de su alcance — la descarté",
                        $"Tocaba código que no le pedí revisar. Problema en el agente «{agent.Name}», no en tu código.");
                    return;
                }
            }

            // Segundo chequeo de dirty: la llamada al LLM puede tardar 30+ segundos — si el usuario
            // empezó a editar el objeto DURANTE ese lapso, la propuesta ya quedó basada en contenido
            // desactualizado. Mejor descartarla que mostrar un diff que choque con la edición en curso.
            if (IsObjectDirty(objName, objType))
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} pasó a tener cambios sin grabar durante el análisis — se descarta la propuesta.");
                PostAgentMessageCollapsed(agent, $"{objType}:{objName} cambió mientras lo revisaba",
                    "Descarto esta propuesta para no chocar con tu edición en curso.");
                return;
            }

            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Validando plan…");
            var vc = ValidateAndCorrect(actions, resp.Explanation);
            var planActions = vc.Item1;
            if (planActions == null || planActions.Count == 0)
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': el plan propuesto no pasó validación (DryRun/Sentinel) — se descarta.");
                PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación",
                    "Se descarta.");
                return;
            }

            // Si el plan validado es idéntico a uno ya aplicado con éxito por este agente
            // sobre este objeto, no hay nada nuevo que hacer — silencio total, sin mensaje.
            var planHash = ComputePlanHash(planActions);
            var hashKey = agent.Name + "::" + AgentKeyOf(objType, objName);
            if (!string.IsNullOrEmpty(planHash) && _agentAppliedPlanHashes.TryGetValue(hashKey, out var existing) && existing == planHash)
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': plan idéntico ya aplicado para {objType}:{objName} — sin cambios pendientes.");
                return;
            }

            // Los agentes NUNCA piden aprobación — ya tienen autorización por definición
            // (su .md existe y está ON). Todo cambio, estructural o de código, se aplica
            // directo y se documenta en la pestaña Documentation del objeto para trazabilidad.
            if (_execEngine == null)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': ExecutionEngine no disponible — no se pudo aplicar el plan en {objType}:{objName}.");
                return;
            }
            MarkAgentSelfApplied(agent.Name, objType, objName);
            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Aplicando cambios…");
            var exec = _execEngine.Execute(_session, planActions);
            if (!exec.Success)
            {
                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Error al aplicar");
                UnmarkAgentSelfApplied(agent.Name, objType, objName);
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo aplicar el plan en {objType}:{objName}: {exec.Error}");
                PostAgentMessageCollapsed(agent, $"no se pudo aplicar el cambio en {objType}:{objName}",
                    exec.Error ?? "Error desconocido.");
                return;
            }
            // Guardar hash del plan aplicado: si el agente vuelve a dispararse sobre el mismo
            // objeto y propone el mismo plan, se saltea sin re-ejecutar ni mostrar mensaje.
            if (!string.IsNullOrEmpty(planHash))
                _agentAppliedPlanHashes[hashKey] = planHash;
            // Documentar en la pestaña Documentation del objeto
            WriteAgentDocumentation(agent, objName, objType, planActions, resp?.Explanation);
            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Completado");
            TryOpenAffectedObjects(planActions);
            var structuralCount = planActions.Count(a => !AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty));
            var codeCount = planActions.Count(a => AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty));
            var summaryParts = new List<string>();
            if (structuralCount > 0) summaryParts.Add($"{structuralCount} cambio(s) estructural(es)");
            if (codeCount > 0) summaryParts.Add($"{codeCount} sugerencia(s) de código comentada(s)");
            PostAgentMessageCollapsed(agent, $"apliqué cambios en {objType}:{objName}: {string.Join(", ", summaryParts)}",
                (string.IsNullOrWhiteSpace(resp?.Explanation) ? "" : resp.Explanation));
            Log.Info($"[GxBrain] Agente '{agent.Name}': plan aplicado en {objType}:{objName} ({planActions.Count} acción(es), {structuralCount} estructural, {codeCount} código).");
        }

        // true si el plan ejecutado realmente cambió algo en la KB. Todas las tools de escritura
        // cuentan como "aplicaron algo" EXCEPTO suggest_code_hunks, que puede devolver éxito con
        // hunksApplied=0 (no-op: todos los hunks ya estaban propuestos por otra corrida). Si TODAS
        // las acciones del plan fueron suggest_code_hunks con hunksApplied=0, no se aplicó nada real.
        private static bool ExecResultAppliedSomething(ExecuteResult exec)
        {
            if (exec.ExecutedTools == null || exec.ExecutedTools.Count == 0) return false;
            for (int i = 0; i < exec.ExecutedTools.Count; i++)
            {
                if (!string.Equals(exec.ExecutedTools[i], "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                    return true; // cualquier otra tool de escritura exitosa cuenta como cambio real

                var data = i < exec.ResultData?.Count ? exec.ResultData[i] : null;
                if (data == null) return true; // sin dato para verificar, asumir que aplicó (no bloquear el aviso)
                try
                {
                    var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(data));
                    var hunksAppliedToken = jObj["hunksApplied"];
                    var hunksApplied = hunksAppliedToken != null ? hunksAppliedToken.ToObject<int>() : -1;
                    if (hunksApplied != 0) return true; // -1 (campo ausente) o >0 = cuenta como cambio real
                }
                catch { return true; } // no se pudo parsear, no bloquear el aviso por las dudas
            }
            return false;
        }

        // Mensaje simple (sin acciones/botones) para que el usuario vea SIEMPRE que un agente corrió,
        // haya propuesto algo o no — antes esto quedaba solo en el log, invisible en el chat. Sin
        // colapsar: se usa cuando el agente SÍ tuvo efecto (dejó una sugerencia, corrida exitosa) — el
        // usuario necesita ver ese contenido de entrada, sin un clic extra.
        private void PostAgentMessage(AgentDefinition agent, string text)
        {
            PostAgentMessageCore(agent, text);
        }

        // Mismo mensaje de agente, pero COLAPSADO por defecto: un resumen corto siempre visible +
        // el detalle oculto hasta que el usuario hace clic (toggle manual por JS — ver
        // toggleAgentCollapse en IeChatHtmlBuilder.cs; el motor real del panel, IE11 embebido, NO
        // soporta <details>/<summary> nativo, verificado contra fuentes reales antes de asumirlo).
        // Uso: agentes SIN efecto (nada que proponer, descartado, interrumpido, ya avisado) — pedido
        // explícito del usuario (2026-07-22): estas tarjetas eran las que más ensuciaban el resumen
        // visual del chat sin aportar nada a simple vista.
        private void PostAgentMessageCollapsed(AgentDefinition agent, string summary, string detail)
        {
            var body = "<div class='agent-collapse'>" +
                "<div class='agent-collapse-summary' onclick='toggleAgentCollapse(this)'>" +
                "<span class='agent-collapse-arrow'>&#9656;</span> " + summary +
                "</div><div class='agent-collapse-detail'>" + detail + "</div></div>";
            PostAgentMessageCore(agent, body);
        }

        private void PostAgentMessageCore(AgentDefinition agent, string bodyHtml)
        {
            try
            {
                var panelJson = BuildPanelJson(bodyHtml, 0, 0, 0m);
                PostPhaseResult(panelJson, header: $"🤖 Agente automático «{agent.Name}»:<br><br>");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] PostAgentMessage('{agent.Name}'): {ex.Message}"); }
        }

        private void PostAgentProgress(string agentRunKey, string label, string status)
        {
            try
            {
                _iePanel?.SendToJs(new { type = "agentProgress", agentRunKey, label, status });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PostAgentProgress: " + ex.Message); }
        }

        // Empuja la lista de corridas de agente EN CURSO al panel (#agentStatus) — visible tanto en
        // el welcome screen como durante el chat, misma área, persiste hasta que se vacía sola.
        private void PushAgentStatus()
        {
            try
            {
                var allRunning = _activeAgentRuns.Values.ToList();
                var running = allRunning.Select(r => new { label = r.Label, @object = r.Object, startedAt = r.StartedAtUnixMs }).ToList();
                var waiting = _coord.DeferredCount;
                _iePanel?.SendToJs(new { type = "agentStatus", running, waiting });
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PushAgentStatus: " + ex.Message); }
        }

        // ¿El objeto tiene cambios sin grabar ("*" en el editor)? Mismo patrón de lookup que
        // TryOpenAffectedObjects (GxBrainCoordinator.PhaseValidation.cs) para resolver el KBObject
        // real por nombre+tipo antes de consultar el documento abierto.
        private bool IsObjectDirty(string objName, string objType)
        {
            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                var kbObj = model?.Objects.GetAll().FirstOrDefault(o =>
                    string.Equals(o.Name, objName, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(objType) || string.Equals(o.TypeDescriptor?.Name, objType, StringComparison.OrdinalIgnoreCase)));
                var docMgr = UIServices.DocumentManager;
                if (kbObj != null && docMgr != null && docMgr.IsOpenDocument(kbObj, out var doc) && doc != null)
                    return doc.Dirty;
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] IsObjectDirty('{objType}:{objName}'): {ex.Message}"); }
            return false;
        }

        // ── Regla global: "los agentes proponen, el usuario decide" ─────────────────────────────
        // Ningún agente aplica código activo, nunca — ni sobre un objeto existente ni sobre uno que
        // este mismo plan crea. Toda 'action' que escriba código (set_part_content/add_rule/
        // add_event) se convierte acá: el código propuesto queda como comentario, atribuido al
        // agente, y el código activo original (si lo había) NO se toca. create_object y demás
        // acciones no-código (add_variable, etc.) pasan sin cambios — la regla es sobre CÓDIGO.
        private const string AgentSuggestionTag = "GxBrain Agente:";

        // Tools de escritura full-rewrite (exigen la part ENTERA) — nunca se ofrecen a un agente de
        // fondo (ver AgentWriteTools): obligan al LLM a retranscribir código que no le interesa, lo
        // que produce dos problemas del mismo origen (bug real, 2026-07-21): duplicación del archivo
        // completo comentado debajo del original, y corrupción de literales al retranscribir texto
        // largo "sin cambiar nada". suggest_code_hunks (CodeHunkApplier) las reemplaza para este caso:
        // ancla a texto exacto existente y solo toca lo pedido, sin retranscribir el resto.
        private static readonly HashSet<string> AgentFullRewriteTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "set_part_content", "add_rule", "add_event"
        };

        // Tools que, DESPUÉS de pasar por ConvertAgentActionsToCommentedSuggestions, quedan
        // garantizadas inertes (código como comentario atribuido, nunca activo) — las únicas dos
        // formas de escritura de código que le llegan a un agente ("set_part_content" es el nombre
        // que toma el resultado convertido de set_part_content/add_rule/add_event; "suggest_code_hunks"
        // ya es inerte de por sí, CodeHunkApplier nunca toca código activo). Cualquier otra tool en el
        // plan final (add_transaction_attribute, add_variable, create_object, delete_object, etc.) es
        // un cambio ESTRUCTURAL real — no existe una versión "comentada" de agregar/borrar un
        // atributo, así que esas SIEMPRE requieren aprobación explícita del usuario (ver RunAgentCore,
        // pedido explícito del usuario 2026-07-22: gap real donde estas tools se aplicaban directo,
        // sin pedir nada, pese a que la documentación del plugin decía que ningún agente aplica
        // cambios reales sin aprobación).
        private static readonly HashSet<string> AgentSafeAfterConversionTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "set_part_content", "suggest_code_hunks"
        };

        // Subconjunto de _writeTools que se ofrece a un agente de fondo: todo el catálogo de
        // escritura MENOS las tools full-rewrite (ver AgentFullRewriteTools) — un agente
        // estructuralmente no puede pedir set_part_content/add_rule/add_event, no depende de que su
        // .md "se porte bien".
        // Instrucciones de MECÁNICA (qué tool usar y cómo) para un agente con permiso de escritura —
        // se inyectan SIEMPRE en código, nunca dependen de que el .md del agente las mencione. Un
        // agente lo escribe un humano en lenguaje de negocio ("agregá X si pasa Y") y no tiene por
        // qué conocer nombres de tools internas de GxBrain — pedido explícito del usuario
        // (2026-07-22). Mismo criterio que el harness de alcance (ChangesExistingLines): lo mecánico
        // vive en código/harness, lo de negocio vive en el .md.
        private const string AgentWriteMechanicsInstructions =
            "Para proponer cualquier cambio de código (agregar, reemplazar o eliminar), usá SIEMPRE " +
            "la tool suggest_code_hunks — es la única forma de proponer código que tenés, nunca " +
            "set_part_content/add_rule/add_event. Parámetros: objectName, objectType, partName " +
            "(SourcePart/RulesPart/EventsPart), y hunks: un array JSON (como STRING) de objetos " +
            "{\"op\": \"insert_after\"|\"insert_before\"|\"replace\"|\"delete\", \"anchor\": \"texto " +
            "EXACTO de una o más líneas que YA existen en la part — copialo literal, no lo reescribas " +
            "de memoria\", \"content\": \"código nuevo (vacío en delete)\"}. insert_after/insert_before " +
            "agregan Content comentado junto al anchor sin tocarlo; replace/delete dejan el anchor " +
            "activo intacto y agregan una nota comentada al lado — nunca reescribas la part entera ni " +
            "reproduzcas código que no estás cambiando.\n\n";

        private List<string> AgentWriteTools()
        {
            var result = (_writeTools ?? new List<string>())
                .Where(t => !AgentFullRewriteTools.Contains(t)).ToList();
            // suggest_code_hunks está excluido de _writeTools (BuildToolLists, exclusivo de chat) —
            // se agrega acá porque es la ÚNICA vía de escritura de código que un agente de fondo
            // tiene permitida.
            result.Add("suggest_code_hunks");
            return result;
        }

        // Fix Problema 3 (corrida 2026-07-23_222309): antes el encabezado se decidía SOLO por
        // actions.Count == 0 ("sin cambios que proponer"), mientras el cuerpo mostraba
        // resp.Explanation tal cual, sin cruzar ambos criterios — si el modelo narraba una propuesta
        // en texto libre sin emitir la acción estructurada correspondiente, encabezado y cuerpo se
        // contradecían. En este punto (después de que flush.Applied/flush.Attempted ya retornaron
        // antes) la señal confiable es "no se generó un cambio APLICABLE" — el encabezado se ancla
        // siempre a esa verdad de terreno, nunca a "sin cambios" a secas cuando el cuerpo trae una
        // observación sustantiva. Genérico: vive en el bloque común de RunAgentCore, aplica a
        // cualquier agente.

        private void WriteAgentDocumentation(AgentDefinition agent, string objName, string objType,
            List<ToolCallEntry> actions, string explanation)
        {
            if (_toolsWrapper == null || string.IsNullOrWhiteSpace(objName)) return;
            if (actions == null || actions.Count == 0) return;
            try
            {
                var ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"--- GxBrain Agente: {agent.Name} [{ts}] ---");
                sb.Append("Acción: ");
                var cleanExpl = !string.IsNullOrWhiteSpace(explanation)
                    ? explanation.Replace("<br>", " ").Replace("<b>", "").Replace("</b>", "").Replace("<code>", "").Replace("</code>", "")
                    : "Cambios automáticos";
                sb.AppendLine(cleanExpl.Length > 200 ? cleanExpl.Substring(0, 197) + "..." : cleanExpl);
                sb.AppendLine("Cambios realizados:");
                foreach (var a in actions)
                {
                    var tool = a?.Tool ?? "?";
                    var attr = a?.Parameters?.TryGetValue("attributeName", out var an) == true ? an?.ToString() : null;
                    var varname = a?.Parameters?.TryGetValue("variableName", out var vn) == true ? vn?.ToString() : null;
                    var part = a?.Parameters?.TryGetValue("partName", out var pn) == true ? pn?.ToString() : null;
                    var createdObj = tool == "create_object" ? (a?.Parameters?.TryGetValue("objectName", out var co) == true ? co?.ToString() : null) : null;

                    if (!string.IsNullOrWhiteSpace(attr))
                        sb.AppendLine($"  • {tool}: {attr}");
                    else if (!string.IsNullOrWhiteSpace(varname))
                        sb.AppendLine($"  • {tool}: &{varname}");
                    else if (!string.IsNullOrWhiteSpace(part))
                        sb.AppendLine($"  • {tool}: {part}");
                    else if (!string.IsNullOrWhiteSpace(createdObj))
                    {
                        var t = a?.Parameters?.TryGetValue("objectType", out var ot) == true ? ot?.ToString() : "?";
                        sb.AppendLine($"  • {tool}: {createdObj} ({t})");
                    }
                    else
                        sb.AppendLine($"  • {tool}");
                }
                sb.AppendLine($"Motivo: Agente autónomo '{agent.Name}' ({agent.Trigger}).");

                string existingDoc = "";
                try
                {
                    var getResult = _toolsWrapper.Invoke("get_part_content",
                        new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType ?? "" }, { "partName", "DocumentationPart" } }, _session);
                    if (getResult?.Success == true && getResult.Data != null)
                    {
                        var jo = Newtonsoft.Json.Linq.JObject.FromObject(getResult.Data);
                        existingDoc = jo["content"]?.ToString() ?? "";
                    }
                }
                catch { }

                var newDoc = string.IsNullOrWhiteSpace(existingDoc)
                    ? sb.ToString().Trim()
                    : sb.ToString().Trim() + "\n\n" + existingDoc.Trim();

                _toolsWrapper.Invoke("set_part_content",
                    new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType ?? "" }, { "partName", "DocumentationPart" }, { "content", newDoc } }, _session);

                Log.Info($"[GxBrain] Agente '{agent.Name}': documentación escrita en DocumentationPart de {objType}:{objName}.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo escribir documentación en {objType}:{objName}: {ex.Message}");
            }
        }

        private (string header, string body) BuildNoActionableChangeCard(AgentDefinition agent, string objType, string objName, string explanation)
        {
            var trimmed = explanation?.Trim();
            bool hasNarrative = !string.IsNullOrEmpty(trimmed) && trimmed.Length >= 20;

            if (!hasNarrative)
                return ($"revisé {objType}:{objName} — sin cambios que proponer", "Sin detalle adicional.");

            // Observabilidad (no cambia la UX que ve el usuario): si el texto usa lenguaje típico de
            // propuesta pero no vino acompañado de una acción estructurada, el modelo probablemente
            // "alucinó" haber propuesto algo — ayuda a diagnosticar ese patrón.
            if (LooksLikeUnstructuredProposal(trimmed))
                Log.Warn($"[GxBrain] Agente '{agent.Name}': narró una propuesta para {objType}:{objName} sin emitir la acción estructurada correspondiente (actions vacío).");

            return ($"revisé {objType}:{objName} — sin un cambio aplicable para proponer",
                $"El agente no generó un cambio concreto para aplicar. Observación del agente:<br><br>{trimmed}");
        }

        private static readonly string[] AgentProposalVerbs =
        {
            "propongo", "agrego", "agregar", "modifico", "modificar", "sugiero", "sugerir", "cambio", "cambiar", "reemplazo", "reemplazar"
        };

        private static bool LooksLikeUnstructuredProposal(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var verb in AgentProposalVerbs)
                if (text.IndexOf(verb, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        // Fix Problema 2 (corrida 2026-07-23_222309): valida el código propuesto por el agente COMO
        // SI estuviera descomentado (activo) ANTES de comentarlo. Causa raíz confirmada: el código
        // llega SIEMPRE comentado al único chequeo disponible en el camino legado (obj.Save() en
        // SetPartContentTool), y suggest_code_hunks no tiene NINGÚN validador en absoluto — el
        // parser de GeneXus nunca ve una sentencia real que validar. Corre ANTES de
        // ConvertAgentActionsToCommentedSuggestions: solo lo que pasa la validación sigue el resto
        // del pipeline (harness de alcance, IsObjectDirty, ValidateAndCorrect) sin cambios.
        //
        // Paso 1 (AgentCodeDomainValidator, texto puro): siempre corre, no requiere el objeto en la
        // KB. Paso 2 (validate_part_syntax, parser real): solo si el objeto YA existe en la KB — un
        // objeto NUEVO creado en este mismo plan no se puede resolver todavía con FindObject (mismo
        // límite documentado en ValidatePartSyntaxTool); ahí corre solo el Paso 1. Nunca persiste
        // nada: validate_part_syntax restaura el Source original en su propio finally.
        private List<string> ValidateAgentProposedCode(AgentDefinition agent, List<ToolCallEntry> actions, string objType, string objName)
        {
            var errors = new List<string>();
            if (actions == null || actions.Count == 0) return errors;

            var createdInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (!string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null)
                    createdInPlan.Add(n.ToString());
            }

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = a.Tool;
                bool isHunks = string.Equals(tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase);
                bool isFullRewrite = AgentFullRewriteTools.Contains(tool ?? string.Empty);
                if (!isHunks && !isFullRewrite) continue; // no es una acción de código, nada que validar acá

                try
                {
                    string partName, actionObjName, actionObjType, mergedActiveContent;

                    if (isHunks)
                    {
                        actionObjName = GetAgentActionParam(a, "objectName");
                        actionObjType = GetAgentActionParam(a, "objectType") ?? objType;
                        partName = GetAgentActionParam(a, "partName");
                        var hunksJson = GetAgentActionParam(a, "hunks");

                        List<CodeHunk> hunks;
                        try { hunks = ParseHunksForValidation(hunksJson); }
                        catch (Exception ex)
                        {
                            Log.Warn($"[GxBrain] ValidateAgentProposedCode: no se pudo parsear 'hunks' de '{agent.Name}' para {actionObjType}:{actionObjName}: {ex.Message}");
                            continue; // no se puede prevalidar acá; suggest_code_hunks lo rechazará igual si el hunk es inválido
                        }

                        var isNewHunkObject = actionObjName != null && createdInPlan.Contains(actionObjName);
                        var existingActive = isNewHunkObject ? string.Empty : ReadCurrentAgentPartContent(partName, actionObjName, actionObjType);
                        mergedActiveContent = CodeHunkApplier.BuildActivePreview(existingActive, hunks, out _);
                    }
                    else
                    {
                        ResolveFullRewriteTarget(a, out partName, out var proposedContent);
                        actionObjName = GetAgentActionParam(a, "objectName");
                        actionObjType = GetAgentActionParam(a, "objectType") ?? objType;
                        var isNewObject = actionObjName != null && createdInPlan.Contains(actionObjName);
                        var existingActive = isNewObject ? string.Empty : ReadCurrentAgentPartContent(partName, actionObjName, actionObjType);
                        mergedActiveContent = string.IsNullOrEmpty(existingActive)
                            ? (proposedContent ?? string.Empty)
                            : existingActive.TrimEnd() + "\n" + (proposedContent ?? string.Empty);
                    }

                    if (string.IsNullOrWhiteSpace(mergedActiveContent)) continue;

                    // Paso 1: validación de dominio, texto puro (siempre corre).
                    var domainViolations = AgentCodeDomainValidator.Validate(mergedActiveContent, actionObjType, partName);
                    foreach (var v in domainViolations)
                        errors.Add($"{actionObjType}:{actionObjName}/{partName}: {v}");

                    // Paso 2: parser real de GeneXus — solo si el objeto ya existe en la KB.
                    var isNewObjectForParser = actionObjName != null && createdInPlan.Contains(actionObjName);
                    if (!isNewObjectForParser && _toolsWrapper != null && !string.IsNullOrWhiteSpace(actionObjName))
                    {
                        var result = _toolsWrapper.Invoke("validate_part_syntax", new Dictionary<string, object>
                        {
                            { "objectName", actionObjName },
                            { "objectType", actionObjType },
                            { "partName",   partName },
                            { "code",       mergedActiveContent }
                        }, _session);

                        if (result?.Success == true && result.Data != null)
                        {
                            var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result.Data));
                            var hasErrors = jObj.Value<bool?>("hasErrors") ?? false;
                            var isValid = jObj.Value<bool?>("isValid") ?? true;
                            if (hasErrors || !isValid)
                            {
                                var errorTexts = (jObj["errors"] as Newtonsoft.Json.Linq.JArray)?
                                    .Select(e => e.Value<string>("text")).Where(t => !string.IsNullOrWhiteSpace(t)).ToList()
                                    ?? new List<string>();
                                var detail = errorTexts.Count > 0 ? string.Join("; ", errorTexts) : (jObj.Value<string>("errorText") ?? "sintaxis inválida");
                                errors.Add($"{actionObjType}:{actionObjName}/{partName}: {detail}");
                            }
                        }
                        else if (result?.Success == false)
                        {
                            // No es un error de sintaxis del código propuesto — puede ser que el objeto
                            // no se haya podido resolver por otra razón, o la tool no esté disponible.
                            // No bloquear la propuesta por un fallo de infraestructura, solo constancia.
                            Log.Warn($"[GxBrain] ValidateAgentProposedCode: validate_part_syntax no pudo correr para {actionObjType}:{actionObjName}: {result?.Error}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[GxBrain] ValidateAgentProposedCode: excepción validando acción de '{agent.Name}' ({tool}): {ex.Message}");
                }
            }

            return errors;
        }

        // Mismo parseo que SuggestCodeHunksTool.ParseHunks, duplicado a propósito (instancia
        // distinta, sin acceso al privado de esa tool) — solo para construir el preview de
        // validación, nunca para aplicar el hunk de verdad (eso sigue siendo responsabilidad
        // exclusiva de suggest_code_hunks/CodeHunkApplier.Apply).
        private static List<CodeHunk> ParseHunksForValidation(string hunksJson)
        {
            if (string.IsNullOrWhiteSpace(hunksJson)) return new List<CodeHunk>();
            var array = Newtonsoft.Json.Linq.JArray.Parse(hunksJson);
            var result = new List<CodeHunk>();
            foreach (var item in array)
            {
                result.Add(new CodeHunk
                {
                    Op = CodeHunk.ParseOp(item.Value<string>("op")),
                    Anchor = item.Value<string>("anchor"),
                    Content = item.Value<string>("content")
                });
            }
            return result;
        }

        private List<ToolCallEntry> ConvertAgentActionsToCommentedSuggestions(AgentDefinition agent, List<ToolCallEntry> actions,
            out List<string> scopeWarnings)
        {
            var result = new List<ToolCallEntry>();
            scopeWarnings = new List<string>();
            if (actions == null) return result;

            var createdInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (!string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null)
                    createdInPlan.Add(n.ToString());
            }

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = a.Tool;

                // suggest_code_hunks ya es intrínsecamente seguro (CodeHunkApplier nunca toca código
                // activo, cada hunk queda comentado y anclado) — pasa igual que create_object/
                // add_variable, pero forzando el nombre real del agente en vez de confiar en lo que
                // el LLM haya puesto (defensa en profundidad: la atribución del comentario no depende
                // de que el modelo no se equivoque).
                if (string.Equals(tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                {
                    var hunkObjName = GetAgentActionParam(a, "objectName");
                    var hunkObjType = GetAgentActionParam(a, "objectType");
                    var hunkPartName = GetAgentActionParam(a, "partName");
                    var isNewHunkObject = hunkObjName != null && createdInPlan.Contains(hunkObjName);
                    if (!isNewHunkObject)
                    {
                        var existing = ReadCurrentAgentPartContent(hunkPartName, hunkObjName, hunkObjType);
                        if (ContentAlreadyHasAgentSuggestion(existing, agent.Name))
                        {
                            Log.Info($"[GxBrain] Agente '{agent.Name}': ya hay una sugerencia propia sin aplicar en {hunkObjType}:{hunkObjName}/{hunkPartName} — no se repite.");
                            continue;
                        }
                    }

                    if (a.Parameters == null) a.Parameters = new Dictionary<string, object>();
                    a.Parameters["agentName"] = agent.Name;
                    result.Add(a);
                    continue;
                }

                bool isCodeWrite = AgentFullRewriteTools.Contains(tool ?? string.Empty);

                if (!isCodeWrite) { result.Add(a); continue; } // create_object, add_variable, etc. — no es código, pasa igual

                var objName = GetAgentActionParam(a, "objectName");
                var objType = GetAgentActionParam(a, "objectType");
                var isNewObject = objName != null && createdInPlan.Contains(objName);

                ResolveFullRewriteTarget(a, out var partName, out var proposedContent);

                // Objeto nuevo (este mismo plan lo crea): no hay código activo previo — el part
                // entero queda comentado desde el arranque, el objeto se crea "inerte" hasta que
                // alguien decida descomentarlo a mano.
                var existingContent = isNewObject ? string.Empty : ReadCurrentAgentPartContent(partName, objName, objType);

                if (!isNewObject && ContentAlreadyHasAgentSuggestion(existingContent, agent.Name))
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': ya hay una sugerencia propia sin aplicar en {objType}:{objName}/{partName} — no se repite.");
                    continue;
                }

                if (!isNewObject && ChangesExistingLines(existingContent, proposedContent))
                    scopeWarnings.Add($"{partName} de {objType}:{objName}");

                var suggestion = BuildCommentedSuggestionBlock(agent.Name, proposedContent);
                var newContent = string.IsNullOrEmpty(existingContent)
                    ? suggestion
                    : existingContent.TrimEnd() + "\n\n" + suggestion;

                result.Add(new ToolCallEntry
                {
                    Tool = "set_part_content",
                    Parameters = new Dictionary<string, object>
                    {
                        { "objectName", objName },
                        { "objectType", objType },
                        { "partName",   partName },
                        { "content",    newContent }
                    }
                });
            }
            return result;
        }

        private static string GetAgentActionParam(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null) return null;
            return action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }

        // Mapeo tool→(partName, contenido propuesto) para las tools full-rewrite (set_part_content/
        // add_rule/add_event). Factorizado (fix Problema 2, corrida 2026-07-23_222309) para que
        // ConvertAgentActionsToCommentedSuggestions y ValidateAgentProposedCode usen EXACTAMENTE el
        // mismo criterio — antes solo vivía inline en ConvertAgentActionsToCommentedSuggestions.
        private static void ResolveFullRewriteTarget(ToolCallEntry action, out string partName, out string proposedContent)
        {
            var tool = action?.Tool;
            if (string.Equals(tool, "add_rule", StringComparison.OrdinalIgnoreCase))
            {
                partName = "RulesPart";
                proposedContent = GetAgentActionParam(action, "ruleText") ?? GetAgentActionParam(action, "rule") ?? GetAgentActionParam(action, "content");
            }
            else if (string.Equals(tool, "add_event", StringComparison.OrdinalIgnoreCase))
            {
                partName = "EventsPart";
                proposedContent = GetAgentActionParam(action, "eventCode") ?? GetAgentActionParam(action, "code") ?? GetAgentActionParam(action, "content");
            }
            else // set_part_content
            {
                partName = GetAgentActionParam(action, "partName");
                proposedContent = GetAgentActionParam(action, "content");
            }
        }

        private static bool ContentAlreadyHasAgentSuggestion(string content, string agentName)
            => !string.IsNullOrEmpty(content) && content.Contains(AgentSuggestionTag + " " + agentName);

        // Heurística de alcance: ¿el contenido propuesto MODIFICA o BORRA alguna línea del código
        // activo, en vez de solo agregar líneas nuevas? Una línea del original que no aparece igual
        // (ni en contenido ni en posición relativa da igual, solo importa "sigue existiendo tal cual")
        // en lo propuesto significa que se tocó o se eliminó — "preservá todo lo demás" es lo primero
        // que las instrucciones en texto de un agente piden, y lo primero que ni el LLM ni la
        // corrección de Sentinel garantizan. No detecta reordenamientos puros de líneas idénticas
        // (falso negativo aceptable: no rompe nada, solo no lo marca como riesgo).
        private static bool ChangesExistingLines(string existingContent, string proposedContent)
        {
            if (string.IsNullOrWhiteSpace(existingContent)) return false;
            var existingLines = existingContent.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.TrimEnd())
                .Where(l => l.Length > 0);
            var proposedLineSet = new HashSet<string>(
                (proposedContent ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()));
            return existingLines.Any(l => !proposedLineSet.Contains(l));
        }

        // Todo el código propuesto queda como comentario de línea ('//'), nunca '/* */' — el código
        // GeneXus propuesto puede traer sus propios '/* ... */' (obligatorios en parm(), por regla
        // del proyecto) y un '*/' adentro cerraría el bloque comentado antes de tiempo, dejando el
        // resto como código activo sin querer.
        private static string BuildCommentedSuggestionBlock(string agentName, string proposedContent)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// {AgentSuggestionTag} {agentName} — sugerencia automática, revisar y aplicar manualmente si corresponde:");
            foreach (var line in (proposedContent ?? "").Replace("\r\n", "\n").Split('\n'))
                sb.AppendLine("// " + line);
            return sb.ToString();
        }

        // Mismo mapeo tool→resultKey que ExecutionEngine.ReadPartContent — duplicado a propósito
        // (instancia distinta, sin acceso al privado de ExecutionEngine) para leer el código ACTIVO
        // real antes de convertir la propuesta del agente en comentario.
        private string ReadCurrentAgentPartContent(string partName, string objName, string objType)
        {
            string readTool, resultKey;
            switch (partName)
            {
                case "SourcePart":    readTool = "get_source_part"; resultKey = "source"; break;
                case "RulesPart":     readTool = "get_rules_part";  resultKey = "rules";  break;
                case "EventsPart":    readTool = "get_events_part"; resultKey = "events"; break;
                default: return string.Empty;
            }
            if (_toolsWrapper == null) return string.Empty;
            try
            {
                var result = _toolsWrapper.Invoke(readTool, new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }, _session);
                if (!result.Success || result.Data == null) return string.Empty;
                var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result.Data));
                return jObj[resultKey]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] ReadCurrentAgentPartContent('{partName}', '{objType}:{objName}'): {ex.Message}");
                return string.Empty;
            }
        }

        // ── Comando de chat /agent list|on|off <índice> ────────────────────────

        // true SOLO si el agente fue habilitado explícitamente con /agent on (default: apagado —
        // pedido explícito del usuario, 2026-07-21: un agente nuevo nunca debe dispararse solo por
        // existir el archivo .md, hace falta que alguien lo prenda a mano). Se consulta en CADA
        // disparo (TriggerAgents), no solo al listar.
        private bool IsAgentEnabled(string agentName)
        {
            if (_settingsSvc == null || _session == null) return false;
            try
            {
                var val = _settingsSvc.ReadStatWithEnv(_session.KbPath, _session.EnvironmentPath, "agent_enabled:" + agentName);
                return val == "true";
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] IsAgentEnabled('{agentName}'): {ex.Message}"); return false; }
        }

        private void SetAgentEnabled(string agentName, bool enabled)
        {
            if (_settingsSvc == null || _session == null) return;
            try
            {
                _settingsSvc.SaveStatWithEnv(_session.KbPath, _session.EnvironmentPath,
                    "agent_enabled:" + agentName, enabled ? "true" : "false");
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] SetAgentEnabled('{agentName}', {enabled}): {ex.Message}"); }
        }

        private const string AgentEnabledKeyPrefix = "agent_enabled:";

        private void ForgetAgentEnabledState(string agentName)
        {
            if (_settingsSvc == null || _session == null || string.IsNullOrEmpty(agentName)) return;
            try
            {
                _settingsSvc.DeleteStatWithEnv(_session.KbPath, _session.EnvironmentPath, AgentEnabledKeyPrefix + agentName);
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] ForgetAgentEnabledState('{agentName}'): {ex.Message}"); }
        }

        // Pedido explícito del usuario (2026-07-23): el recuerdo on/off de un agente no debe
        // sobrevivir a que se borre su archivo .md — si no, un agente nuevo con el mismo nombre
        // heredaría el estado (posiblemente ON) de uno que ya no existe, en vez de nacer OFF como
        // corresponde a todo agente recién escaneado. Se llama en cada /agent (list/on/off), que ya
        // reescanea las carpetas antes — currentAgents es siempre la lista fresca post-reescaneo.
        private void PruneStaleAgentEnabledKeys(IReadOnlyList<AgentDefinition> currentAgents)
        {
            if (_settingsSvc == null || _session == null) return;
            try
            {
                var known = new HashSet<string>(
                    (currentAgents ?? new List<AgentDefinition>()).Select(a => a.Name),
                    StringComparer.OrdinalIgnoreCase);

                var keys = _settingsSvc.ReadStatKeysWithPrefixWithEnv(
                    _session.KbPath, _session.EnvironmentPath, AgentEnabledKeyPrefix);

                foreach (var key in keys)
                {
                    var name = key.Substring(AgentEnabledKeyPrefix.Length);
                    if (known.Contains(name)) continue;
                    _settingsSvc.DeleteStatWithEnv(_session.KbPath, _session.EnvironmentPath, key);
                    Log.Info($"[GxBrain] /agent: recuerdo ON/OFF de '{name}' eliminado (ya no tiene archivo .md).");
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PruneStaleAgentEnabledKeys: " + ex.Message); }
        }

        // ── /agent new <descripción>: generación directa con LLM ─────────────────────────

        // Catálogo REAL de tools para el wizard — en vivo, desde ToolRegistry (la misma fuente que usa
        // BuildToolLists para chat/terminal). Nunca una lista fija en el prompt: agregar/sacar una tool
        // del registro se refleja acá solo, sin tocar este método. Cada línea trae nombre con prefijo
        // gxbrain_ (la convención que usa el campo tools: del YAML), si es lectura o escritura, a qué
        // tipos de objeto aplica, y su descripción real — así el modelo elige con criterio, no adivina.
        private string BuildAgentWizardToolCatalog()
        {
            try
            {
                var sb = new StringBuilder();

                // Tools "sintéticas" del pipeline de escritura (McpHttpServer.BuildToolList): no viven
                // en ToolRegistry porque no son IKbTool — son el mecanismo fijo de contexto+validación+
                // aplicación que usa TODO agente que escriba. No son una lista adivinada: son las 4
                // piezas estructurales del pipeline, documentadas donde se definen de verdad.
                sb.AppendLine("- gxbrain_get_context (lectura; aplica a: todos los tipos): primer paso obligatorio antes de crear o modificar — trae el contexto real del objeto (RAG + skills + estado actual).");
                sb.AppendLine("- gxbrain_validate_plan (escritura; aplica a: todos los tipos): valida y corrige el plan contra GeneXus (DryRun + Sentinel) ANTES de aplicar. Obligatoria para cualquier agente que proponga cambios.");
                sb.AppendLine("- gxbrain_get_plan_status (lectura; aplica a: todos los tipos): consulta el resultado de un validate_plan asíncrono — siempre va junto con validate_plan.");
                sb.AppendLine("- gxbrain_apply_plan (escritura; aplica a: todos los tipos): aplica un plan ya validado. Obligatoria para cualquier agente con commented: false que deba aplicar sus propios cambios.");

                var reg = new ToolRegistry(_recycleBin, _memory);
                var all = reg.GetAll();
                foreach (var t in all.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var kind = t.IsReadOnly ? "lectura" : "escritura";
                    var types = (t.ApplicableTypes == null || t.ApplicableTypes.Count == 0)
                        ? "todos los tipos" : string.Join(", ", t.ApplicableTypes);
                    sb.AppendLine($"- gxbrain_{t.Name} ({kind}; aplica a: {types}): {t.Description}");
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] BuildAgentWizardToolCatalog falló: " + ex.Message);
                return null;
            }
        }

        // Modo single-turn: el usuario ya describió todo en el mensaje, el LLM genera el .md.
        private string HandleAgentWizardDirect(string description, string scope = "kb")
        {
            if (_llmClient == null)
                return "Motor LLM no disponible — no se puede generar el agente en este momento.";

            var wizardModel = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel;

            // Recolectar contexto: agentes ya existentes y sus dependencias
            var sb = new StringBuilder();
            if (_agentLoader != null && _agentLoader.All.Count > 0)
            {
                sb.AppendLine("Agentes YA existentes (podés declarar dependencia con depends_on):");
                foreach (var a in _agentLoader.All)
                {
                    var deps = a.DependsOn != null && a.DependsOn.Count > 0
                        ? " (depende de: " + string.Join(", ", a.DependsOn) + ")"
                        : "";
                    sb.AppendLine($"  - {a.Name} [{a.Trigger}]{deps}");
                }
            }
            else
            {
                sb.AppendLine("No hay agentes existentes todavía — el nuevo agente no necesita depends_on.");
            }
            var existingAgentsCtx = sb.ToString();

            // Pedido explícito del usuario (2026-07-29, causa raíz verificada leyendo el código):
            // el prompt del wizard AFIRMABA "las herramientas gxbrain_* en tu contexto son solo de
            // referencia" pero nunca se armaba ni se mandaba ningún catálogo — el modelo elegía
            // nombres de tools de memoria, sin nada real delante, así que agentes generados quedaban
            // sin la herramienta que su propia tarea necesitaba (bug real reproducido: un agente que
            // debía "inferir a qué tabla pertenece un atributo" nunca tuvo una tool capaz de
            // responder eso). Se arma acá el catálogo REAL, en vivo, desde el mismo ToolRegistry que
            // usa todo el resto del plugin (chat, terminal, agentes) — nunca una lista fija en el
            // prompt: si mañana se agrega o saca una tool del registro, esto se actualiza solo.
            var toolCatalogCtx = BuildAgentWizardToolCatalog();

            // Mismo criterio para el RAG (bug real reproducido antes, 2026-07-29): el wizard nunca
            // consultaba el RAG (a diferencia del chat normal y de la corrida real de un agente ya
            // creado, que sí usan DynamicContext), por eso inventaba sintaxis de reglas que no existe
            // (ej. NoAccept con un mensaje entre comillas) pese a estar documentada correctamente en
            // el RAG. Se trae acá el mismo mecanismo de "RAG por mención" (KnowledgeLoader.
            // GetMentionedRag) que ya usa Sentinel, filtrando por las palabras de la descripción.
            string wizardRagCtx = null;
            try
            {
                var wizardKnowledge = new KnowledgeLoader(ComputeKnowledgePath(), GxBrainDir());
                wizardRagCtx = wizardKnowledge.GetMentionedRag(description, excludeType: null);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentWizardDirect: GetMentionedRag falló: " + ex.Message); }

            var wizardPrompt =
                "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                "IMPORTANTE: esto es un GENERADOR DE ARCHIVOS, no un asistente de chat. NO es una conversación con un\n" +
                "usuario. NO propongas fases. NO preguntes nada. NO pidas aprobación. NO confirmes.\n" +
                "Más abajo tenés, bajo '## Herramientas gxbrain_* disponibles', el catálogo REAL y COMPLETO\n" +
                "de las tools existentes — es la ÚNICA fuente válida de nombres. Están ahí SOLO DE\n" +
                "REFERENCIA: para que conozcas los nombres reales y elijas los correctos para el campo\n" +
                "tools: del YAML — NUNCA inventes un nombre que no esté en esa lista.\n" +
                "NO las invoques — no son para ejecutar, son para COPIAR SUS NOMBRES EXACTOS al archivo .md.\n" +
                "Tu ÚNICA tarea es generar el texto de un archivo .md con front-matter YAML.\n" +
                "Respondé ÚNICAMENTE con el contenido del archivo .md, sin markdown fences, sin texto antes ni después.\n" +
                "[/DIRECTIVA INTERNA]\n\n" +
                LanguageDirective(_language) + "\n\n" +
                "Generá la definición de un agente GxBrain en formato Markdown con front-matter YAML.\n\n" +
                "Estructura OBLIGATORIA:\n" +
                "---\n" +
                "name: nombre-del-agente (breve, sin espacios, guiones para separar palabras)\n" +
                "trigger: on_open | on_create | on_modify | on_manual (elegí el que mejor encaje)\n" +
                "objectTypes: [Transaction, Procedure, WebPanel, Panel, SDT, Table] (solo los relevantes)\n" +
                "tools: [gxbrain_get_transaction_attributes, gxbrain_validate_plan] (nombres EXACTOS de las\n" +
                "  tools gxbrain_* que el agente necesita. NUNCA uses [read] ni [read, write].)\n" +
                "commented: true | false (true = código comentado, false = código activo. SIEMPRE incluir este campo)\n" +
                "depends_on: [otro-agente] (opcional — solo si NECESITA que otro agente corra antes)\n" +
                "---\n\n" +
                "Instrucciones claras y concretas (texto libre después del segundo ---).\n" +
                "Usa lenguaje imperativo: \"revisa\", \"verifica\", \"agrega\", \"propone\".\n" +
                "Estructura en pasos numerados si son varios. Especifica QUÉ revisar, CÓMO actuar y CUÁNDO no actuar.\n\n" +
                "REGLAS:\n" +
                "- El nombre DEBE ser corto, descriptivo y sin espacios (guiones para separar).\n" +
                "- Elige el trigger más natural: on_create para objetos nuevos, on_modify para cambios, on_open para revisión.\n" +
                "- objectTypes: solo los tipos donde aplica. Vacío = todos los tipos (casi nunca quieres esto).\n" +
                "- tools: usa SOLO nombres de las herramientas gxbrain_* visibles en tu contexto.\n" +
                "  Copia los nombres EXACTOS tal como aparecen (ej: gxbrain_get_source_part).\n" +
                "  NUNCA uses [read] ni [read, write] — esos formatos son obsoletos.\n" +
                "  Las tools van EXCLUSIVAMENTE en el YAML, JAMÁS en el cuerpo.\n" +
                "- depends_on: SOLO si este agente necesita que otro corra antes. Si no, omite el campo.\n" +
                "- Las instrucciones (cuerpo) deben decir QUÉ hacer y EN QUÉ ORDEN, en lenguaje natural.\n" +
                "  NO menciones tools en el cuerpo — el usuario no las conoce. Las tools van solo en el YAML.\n" +
                "- Si el agente crea objetos o atributos, DEBE verificar primero si ya existen.\n" +
                "- NO uses nombres de objetos hardcodeados (ej. \"AuditoriaSeguridad\") a menos que sea parte del diseño.\n" +
                "- Si abajo hay una sección '## RAG relevante', esa es la ÚNICA fuente válida para sintaxis de\n" +
                "  GeneXus (reglas, eventos, etc.) — usala tal cual, NUNCA inventes una sintaxis distinta.\n" +
                "- COHERENCIA instrucciones↔tools (bug real reproducido 2026-07-29): si el cuerpo le pide al\n" +
                "  agente 'averiguar', 'inferir', 'determinar' o 'buscar' algo sobre la KB (ej. a qué tabla\n" +
                "  pertenece un atributo, qué nivel tiene una transacción, qué propiedades tiene un objeto),\n" +
                "  el campo tools: DEBE incluir una herramienta capaz de responder ESA pregunta puntual —\n" +
                "  gxbrain_get_source_part SOLO sirve para código fuente (Procedure/DataProvider/Report/\n" +
                "  MasterPage/BC/DataView), NUNCA para inspeccionar un Attribute u otro objeto sin código.\n" +
                "  Para dudas sobre atributos/tablas/propiedades usa gxbrain_get_object_properties,\n" +
                "  gxbrain_get_transaction_attributes o gxbrain_search_kb_objects, según corresponda. Si\n" +
                "  ninguna tool disponible puede resolver esa pregunta, NO le pidas esa inferencia al agente\n" +
                "  — reescribí las instrucciones para que actúe solo con lo que sí puede consultar.\n\n" +
                existingAgentsCtx + "\n" +
                "## Herramientas gxbrain_* disponibles (catálogo real, único válido para el campo tools:)\n" +
                (string.IsNullOrWhiteSpace(toolCatalogCtx) ? "(no se pudo cargar el catálogo — no declares tools inventadas, dejá la lista vacía)\n\n" : toolCatalogCtx + "\n") +
                (string.IsNullOrWhiteSpace(wizardRagCtx) ? "" : "## RAG relevante (fuente real, no inventes otra sintaxis)\n" + wizardRagCtx + "\n\n") +
                "Descripción del usuario:\n" + description;

            try
            {
                var opts = new LlmRunOptions
                {
                    SessionId = (_chatSessionId ?? _session.SessionId) + "::agent-wizard::" + Guid.NewGuid().ToString("N"),
                    AgentType = "wizard",
                    Model = wizardModel,
                    Purpose = "agent-wizard",
                    TimeoutSeconds = 120,
                    StaticContext = "## GENERADOR DE AGENTES (no es un chat)\n" +
                        LanguageDirective(_language) + "\n" +
                        "Sos un generador de definiciones de agentes GxBrain. Tu única tarea es producir\n" +
                        "el texto de un archivo .md con front-matter YAML.\n" +
                        "- Las herramientas gxbrain_* en tu contexto son SOLO DE REFERENCIA: úsalas para elegir\n" +
                        "  los nombres correctos en el campo tools: del YAML. NO las invoques — no las ejecutes.\n" +
                        "- NO inspecciones la KB. NO busques objetos.\n" +
                        "- NO propongas fases. NO dividas en pasos fuera del archivo.\n" +
                        "- NO pidas aprobación. NO preguntes nada. NO confirmes.\n" +
                        "- Respondé ÚNICAMENTE con el contenido del archivo .md, sin texto antes ni después, sin markdown fences.\n"
                };

                // Reintento con feedback puntual (bug real reproducido 2026-07-29, modelo
                // deepseek-v4-flash-free): el LLM a veces omite el "---" de cierre del front-matter
                // o deja 'name' vacío/inválido. El parser ya tolera el cierre faltante (AgentLoader.
                // ParseAgent), pero si igual no se puede rescatar un 'name' válido, se reintenta UNA
                // vez señalando el error concreto antes de rendirse.
                const int maxAttempts = 2;
                LlmResponse resp = null;
                string generatedMd = null;
                AgentDefinition parsedCheck = null;
                string agentName = null;

                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    var promptForAttempt = wizardPrompt;
                    if (attempt > 1)
                    {
                        promptForAttempt += "\n\nATENCIÓN: tu respuesta anterior no se pudo interpretar " +
                            "(front-matter incompleto o campo 'name' vacío/inválido). Repetí la generación " +
                            "asegurándote de incluir el '---' de CIERRE del front-matter antes del cuerpo, " +
                            "y un campo 'name' no vacío.";
                    }

                    opts.SessionId = (_chatSessionId ?? _session.SessionId) + "::agent-wizard::" + Guid.NewGuid().ToString("N");
                    _chatTurnActive = true;
                    try { resp = _llmClient.Run(opts, promptForAttempt); }
                    finally { _chatTurnActive = false; }

                    generatedMd = (resp?.Explanation ?? "").Trim();
                    if (string.IsNullOrEmpty(generatedMd) || generatedMd.Length < 30)
                    {
                        if (attempt == maxAttempts)
                            return "El LLM no generó una definición válida tras reintentar. Intentá de nuevo con una descripción más detallada.";
                        continue;
                    }

                    // Re-parsear con el MISMO parser que usa AgentLoader en producción (no una extracción
                    // manual aparte) — bug real reproducido (2026-07-29): el LLM generó 'tools:' en YAML
                    // multilínea con guiones en vez del formato inline pedido en el prompt; una extracción
                    // manual como la de antes solo miraba 'name' y no detectaba que 'tools'/'trigger'
                    // habían quedado mal formados, así que el .md se grababa igual, se marcaba con
                    // "# @gxbrain" (lo que además apaga ValidateAgentTools, la única red de seguridad que
                    // podía haberlo corregido después) y el agente quedaba INVALID para siempre sin que
                    // nadie se enterara. Re-parsear acá con la función real, ANTES de grabar y marcar,
                    // detecta el problema en el momento y evita persistir un agente roto.
                    parsedCheck = AgentLoader.ParseAgent(generatedMd, "<wizard>");
                    agentName = parsedCheck?.Name;

                    if (!string.IsNullOrWhiteSpace(agentName)) break;

                    if (attempt == maxAttempts)
                        return "El LLM generó una definición sin nombre de agente válido tras reintentar. Intentá de nuevo.<br><br>Contenido generado:<br><pre>" +
                            WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";
                }

                if (parsedCheck.Trigger == AgentTrigger.Unknown)
                    return "El LLM generó un 'trigger' no reconocido (debe ser on_open, on_create, on_modify u on_manual). Intentá de nuevo.<br><br>Contenido generado:<br><pre>" +
                        WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";

                if (!parsedCheck.CanRead && !parsedCheck.CanWrite &&
                    (parsedCheck.DeclaredTools == null || parsedCheck.DeclaredTools.Count == 0))
                    return "El LLM generó el campo 'tools' vacío o en un formato que no se pudo interpretar " +
                        "(debe ser <code>tools: [gxbrain_x, gxbrain_y]</code> en una sola línea, o una lista YAML " +
                        "con guiones). El agente quedaría sin ninguna herramienta y no podría hacer nada. " +
                        "Intentá de nuevo.<br><br>Contenido generado:<br><pre>" +
                        WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";

                // Pedido explícito del usuario (2026-07-29): algunas tools son estructurales para
                // CUALQUIER agente — no quedan a criterio del LLM aunque el prompt ya se lo pida (eso
                // es best-effort, esto es garantía). get_context es el primer paso obligatorio de
                // cualquier agente (lectura); validate_plan/get_plan_status/apply_plan son el pipeline
                // fijo de escritura — si el agente ya puede escribir (CanWrite, detectado por
                // AgentLoader a partir de las tools que el LLM sí declaró), se agregan las tres.
                parsedCheck.DeclaredTools = parsedCheck.DeclaredTools ?? new List<string>();
                if (!parsedCheck.DeclaredTools.Any(t => string.Equals(t, "gxbrain_get_context", StringComparison.OrdinalIgnoreCase)))
                    parsedCheck.DeclaredTools.Add("gxbrain_get_context");
                if (parsedCheck.CanWrite)
                {
                    foreach (var required in new[] { "gxbrain_validate_plan", "gxbrain_get_plan_status", "gxbrain_apply_plan" })
                        if (!parsedCheck.DeclaredTools.Any(t => string.Equals(t, required, StringComparison.OrdinalIgnoreCase)))
                            parsedCheck.DeclaredTools.Add(required);
                }
                parsedCheck.CanRead = true;

                // Guardar en la carpeta agents/ de la KB o del plugin según el alcance elegido.
                bool isGlobal = string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase);
                string agentsDir;
                string knowledgePath = null;
                if (isGlobal)
                {
                    knowledgePath = ComputeKnowledgePath();
                    agentsDir = Path.Combine(knowledgePath, "agents");
                }
                else
                {
                    var gxBrainDir = GxBrainDir();
                    if (string.IsNullOrEmpty(gxBrainDir))
                        return "No se pudo determinar la carpeta de GxBrain para esta KB.";
                    agentsDir = Path.Combine(gxBrainDir, "agents");
                }
                Directory.CreateDirectory(agentsDir);

                var safeFileName = agentName.Replace(" ", "-").ToLowerInvariant();
                // Sanitizar nombre de archivo
                foreach (var c in Path.GetInvalidFileNameChars())
                    safeFileName = safeFileName.Replace(c.ToString(), "");
                var filePath = Path.Combine(agentsDir, safeFileName + ".md");

                // Si ya existe, no sobreescribir — agregar sufijo numérico
                if (File.Exists(filePath))
                {
                    int suffix = 1;
                    string baseName = safeFileName;
                    while (File.Exists(filePath))
                    {
                        safeFileName = baseName + "-" + suffix;
                        filePath = Path.Combine(agentsDir, safeFileName + ".md");
                        suffix++;
                    }
                }

                // Pedido explícito del usuario (2026-07-29): no confiar en que el LLM haya respetado
                // el formato inline 'tools: [a, b, c]' pedido en el prompt — reproducido en vivo, el
                // LLM volvió a generar YAML multilínea con guiones pese a la instrucción explícita.
                // Ya no rompe el parseo (fix del formato multilínea en AgentLoader), pero seguía sin
                // ser el formato pedido. En vez de perseguir el cumplimiento del LLM, se reconstruye
                // el front-matter en formato canónico a partir de 'parsedCheck' (lo que YA se parseó
                // y validó arriba) — determinístico, no depende de cómo el LLM decida escribirlo.
                var normalizedMd = BuildNormalizedAgentMarkdown(parsedCheck);
                File.WriteAllText(filePath, normalizedMd + "\n\n# @gxbrain\n", new UTF8Encoding(false));

                // Recargar AgentLoader para que el nuevo agente esté disponible inmediatamente
                try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
                catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentWizard (reload AgentLoader): " + ex.Message); }

                PruneStaleAgentEnabledKeys(_agentLoader?.All);

                Log.Info($"[GxBrain] Agente '{agentName}' creado vía wizard en '{filePath}' (alcance: {scope}).");
                // Pedido explícito del usuario (2026-07-29): mostrar /agent list automáticamente al
                // terminar /agent new (en sus dos variantes — directa y wizard paso a paso, ambas
                // pasan por este único punto de éxito), para confirmar en el momento si el agente
                // recién creado quedó ON/OFF/INVALID sin que el usuario tenga que pedirlo aparte.
                return $"Agente <b>{WebUtility.HtmlEncode(agentName)}</b> creado correctamente.<br>" +
                    $"Alcance: <b>{WebUtility.HtmlEncode(isGlobal ? "global (todas las KB)" : "esta KB")}</b><br>" +
                    $"Archivo: <code>{WebUtility.HtmlEncode(safeFileName + ".md")}</code><br>" +
                    $"Edita el .md a mano si necesitas ajustar algo.<br><br>" +
                    BuildAgentListHtml(_agentLoader?.All ?? new List<AgentDefinition>());
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] HandleAgentWizardDirect falló.", ex);
                return "Error al generar el agente: " + ex.Message;
            }
        }

        // Reconstruye el .md de un agente en formato canónico (front-matter con listas SIEMPRE
        // inline '[a, b, c]') a partir de una AgentDefinition ya parseada — usado por
        // HandleAgentWizardDirect para no depender de que el LLM haya respetado el formato pedido
        // en el prompt. 'agent.Instructions' ya viene sin el front-matter (extraído por ParseAgent).
        private static string BuildNormalizedAgentMarkdown(AgentDefinition agent)
        {
            var sb = new StringBuilder();
            sb.Append("---\n");
            sb.Append("name: ").Append(agent.Name).Append('\n');
            sb.Append("trigger: ").Append(TriggerToYaml(agent.Trigger)).Append('\n');
            sb.Append("objectTypes: [").Append(string.Join(", ", agent.ObjectTypes ?? new List<string>())).Append("]\n");
            sb.Append("tools: [").Append(string.Join(", ", ToolsYamlItems(agent))).Append("]\n");
            sb.Append("commented: ").Append(agent.Commented ? "true" : "false").Append('\n');
            if (agent.DependsOn != null && agent.DependsOn.Count > 0)
                sb.Append("depends_on: [").Append(string.Join(", ", agent.DependsOn)).Append("]\n");
            sb.Append("---\n\n");
            sb.Append(agent.Instructions ?? "");
            return sb.ToString();
        }

        private static string TriggerToYaml(AgentTrigger trigger)
        {
            switch (trigger)
            {
                case AgentTrigger.OnOpen: return "on_open";
                case AgentTrigger.OnCreate: return "on_create";
                case AgentTrigger.OnModify: return "on_modify";
                case AgentTrigger.OnManual: return "on_manual";
                // No debería llegar acá — HandleAgentWizardDirect ya rechaza Trigger == Unknown
                // antes de llamar a este método.
                default: return "on_manual";
            }
        }

        // Nombres concretos de tools si los hay (caso normal); si no, el formato legado
        // [read]/[write]/[read, write] derivado de CanRead/CanWrite (caso que el usuario haya
        // escrito literalmente 'read'/'write' en vez de tools gxbrain_* concretas).
        private static List<string> ToolsYamlItems(AgentDefinition agent)
        {
            if (agent.DeclaredTools != null && agent.DeclaredTools.Count > 0)
                return agent.DeclaredTools;

            var legacy = new List<string>();
            if (agent.CanRead) legacy.Add("read");
            if (agent.CanWrite) legacy.Add("write");
            return legacy;
        }

        private void ValidateAgentTools(AgentDefinition agent)
        {
            if (agent.HasGxBrainMarker || agent.DeclaredTools == null || agent.DeclaredTools.Count > 0) return;
            if (_llmClient == null) { Log.Warn($"[GxBrain] ValidateAgentTools: _llmClient no disponible para '{agent.Name}'."); return; }

            var sourcePath = agent.SourcePath;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                Log.Warn($"[GxBrain] ValidateAgentTools: '{agent.Name}' no tiene SourcePath válido ('{sourcePath}').");
                return;
            }

            Log.Info($"[GxBrain] ValidateAgentTools: '{agent.Name}' no declara tools concretas — pidiendo al LLM que las determine.");
            var body = File.ReadAllText(sourcePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(body)) return;

            try
            {
                var rewritePrompt = "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                    "IMPORTANTE: sos un reescritor de archivos de agente GxBrain. NO llames herramientas MCP.\n" +
                    "NO preguntes. NO pidas aprobación. Tu ÚNICA tarea es reescribir el archivo que te paso,\n" +
                    "agregando en el YAML front-matter el campo 'tools:' con los nombres EXACTOS de las\n" +
                    "tools gxbrain_* que el agente necesita según sus instrucciones.\n" +
                    "IMPORTANTE: si el cuerpo del agente menciona nombres de tools gxbrain_*, ELIMINALOS\n" +
                    "del cuerpo. El cuerpo debe contener ÚNICAMENTE instrucciones de negocio en lenguaje\n" +
                    "natural, sin referencias a tools. Las tools SOLO deben aparecer en el campo 'tools:'\n" +
                    "del YAML. Mantené TODO el resto del archivo intacto.\n" +
                    "Respondé ÚNICAMENTE con el contenido completo del archivo .md,\n" +
                    "sin markdown fences, sin texto antes ni después.\n" +
                    "[/DIRECTIVA INTERNA]\n\n" +
                    "Archivo actual del agente:\n" + body;

                var opts = new LlmRunOptions
                {
                    SessionId = (_chatSessionId ?? _session?.SessionId ?? "agent") + "::validate-tools::" + Guid.NewGuid().ToString("N"),
                    AgentType = "wizard",
                    Model = _agentModel ?? _model,
                    Purpose = "agent-validate-tools",
                    TimeoutSeconds = 60,
                    StaticContext = "## REESCRITOR DE AGENTES (no es un chat)\n" +
                        "Reescribí el archivo .md del agente agregando 'tools: [gxbrain_*, ...]' con los\n" +
                        "nombres exactos de las tools que necesita. NO cambies nada más.\n" +
                        "- NO llames herramientas MCP. NO inspecciones la KB.\n" +
                        "- Respondé ÚNICAMENTE con el archivo completo, sin texto extra.\n"
                };

                _chatTurnActive = true;
                LlmResponse resp;
                try { resp = _llmClient.Run(opts, rewritePrompt); }
                finally { _chatTurnActive = false; }

                var rewritten = (resp?.Explanation ?? "").Trim();
                if (string.IsNullOrEmpty(rewritten) || rewritten.Length < 30)
                {
                    Log.Warn($"[GxBrain] ValidateAgentTools: LLM no generó reescritura válida para '{agent.Name}'.");
                    return;
                }

                rewritten = rewritten.TrimStart() + "\n\n# @gxbrain\n";
                File.WriteAllText(sourcePath, rewritten, new UTF8Encoding(false));
                Log.Info($"[GxBrain] ValidateAgentTools: '{agent.Name}' reescrito con marker # @gxbrain en '{sourcePath}'.");

                try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
                catch (Exception ex) { Log.Warn("[GxBrain] ValidateAgentTools (reload AgentLoader): " + ex.Message); }
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] ValidateAgentTools: error validando '{agent.Name}': {ex.Message}");
            }
        }

        // ── Wizard paso a paso: /agent new (sin descripción) ────────────────────────────
        // Cada paso envía una pregunta al usuario y espera su respuesta en el siguiente
        // mensaje del chat. El estado se guarda en _agentWizard (GxBrainCoordinator.cs).
        // Al completar el paso 6 (descripción), se llama al LLM para generar el .md final.
        // Si el usuario escribe cualquier /comando durante el wizard, se cancela.
        internal string ProcessAgentWizardStep(string userResponse)
        {
            if (_agentWizard == null) return "Wizard inactivo.";

            try
            {
                // Procesar la respuesta del paso anterior
                if (_agentWizard.Step > 0 && !string.IsNullOrWhiteSpace(userResponse))
                {
                    switch (_agentWizard.Step)
                    {
                        case 1: _agentWizard.Name = userResponse.Trim(); break;
                        case 2: _agentWizard.Scope = userResponse.Trim().ToLowerInvariant(); break;
                        case 3: _agentWizard.Triggers = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).ToList(); break;
                        case 4: _agentWizard.ObjectTypes = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList(); break;
                        case 5: _agentWizard.DependsOn = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList(); break;
                        case 6: _agentWizard.Commented = !string.Equals(userResponse.Trim(), "no", StringComparison.OrdinalIgnoreCase); break;
                        case 7: _agentWizard.Description = userResponse.Trim(); break;
                    }
                }

                // Avanzar al siguiente paso
                _agentWizard.Step++;

                var depsText = _agentWizard.DependsOn.Count > 0 && !_agentWizard.DependsOn.Any(d => d == "ninguno")
                    ? string.Join(", ", _agentWizard.DependsOn) : "(ninguno)";

                switch (_agentWizard.Step)
                {
                    case 1:
                        return "🎯 <b>CREACIÓN DE AGENTE — Paso 1/7</b><br><br>" +
                            "¿<b>Nombre</b> del agente?<br>" +
                            "Corto, sin espacios, guiones para separar palabras.<br>" +
                            "Ej: <code>revisor-tenant</code>, <code>auditor-datos</code>";

                    case 2:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br><br>" +
                            "🎯 <b>Paso 2/7 — ¿Alcance?</b><br><br>" +
                            "• <code>kb</code> — solo en ESTA KB<br>" +
                            "• <code>global</code> — en TODAS las KB que usan este plugin<br><br>" +
                            "Respondé: <code>kb</code> o <code>global</code>";

                    case 3:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b> | Alcance: <b>{_agentWizard.Scope}</b><br><br>" +
                            "🎯 <b>Paso 3/7 — ¿Cuándo se dispara?</b><br><br>" +
                            "• <code>on_open</code> — al abrir el objeto<br>" +
                            "• <code>on_create</code> — al crear un objeto nuevo<br>" +
                            "• <code>on_modify</code> — al modificar y grabar<br>" +
                            "• <code>on_manual</code> — solo manual: <code>/agent run &lt;nombre&gt;</code><br><br>" +
                            "Podés elegir varios, separados por coma. Ej: <code>on_create, on_modify</code>";

                    case 4:
                        var triggersText = _agentWizard.Triggers.Count > 0 ? string.Join(", ", _agentWizard.Triggers) : "(ninguno)";
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Triggers: <b>{triggersText}</b><br><br>" +
                            "🎯 <b>Paso 4/7 — ¿Tipos de objeto?</b><br><br>" +
                            "• <code>Transaction</code>, <code>Procedure</code>, <code>WebPanel</code>, <code>Panel</code>, <code>SDT</code>, <code>Table</code><br>" +
                            "Varios separados por coma. Vacío = todos los tipos.<br>" +
                            "Ej: <code>Transaction, Procedure</code>";

                    case 5:
                        var objTypesText = _agentWizard.ObjectTypes.Count > 0 ? string.Join(", ", _agentWizard.ObjectTypes) : "(todos)";
                        var existingAgents = new StringBuilder();
                        if (_agentLoader != null && _agentLoader.All.Count > 0)
                        {
                            existingAgents.Append("<br><br><b>Agentes disponibles:</b><br>");
                            for (int i = 0; i < _agentLoader.All.Count; i++)
                            {
                                var a = _agentLoader.All[i];
                                if (string.Equals(a.Name, _agentWizard.Name, StringComparison.OrdinalIgnoreCase)) continue;
                                existingAgents.Append($"• <code>{WebUtility.HtmlEncode(a.Name)}</code> [{a.Trigger}]<br>");
                            }
                        }
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Tipos: <b>{objTypesText}</b><br><br>" +
                            "🎯 <b>Paso 5/7 — ¿Depende de otros agentes?</b><br><br>" +
                            "Nombres de agentes que DEBEN correr antes, separados por coma.<br>" +
                            "Si no depende de nadie, respondé: <code>ninguno</code>" +
                            existingAgents.ToString();

                    case 6:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Dependencias: <b>{depsText}</b><br><br>" +
                            "🎯 <b>Paso 6/7 — ¿Código comentado?</b><br><br>" +
                            "• <code>si</code> — el código/reglas se insertan COMENTADOS. El usuario decide si descomentarlos a mano (recomendado).<br>" +
                            "• <code>no</code> — el código se inserta ACTIVO, aplicándose directo en la KB.<br><br>" +
                            "Respondé: <code>si</code> o <code>no</code>";

                    case 7:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Dependencias: <b>{depsText}</b><br><br>" +
                            "🎯 <b>Paso 7/7 — ¿Qué debe hacer?</b><br><br>" +
                            "Describí en palabras, con detalle. El LLM lo convertirá en instrucciones formales.<br>" +
                            "Ej: <i>Revisa que toda transacción nueva tenga el atributo EmpresaTenantId. Si no lo tiene, lo agrega.</i>";

                    case 8:
                        // Generar el .md con toda la info recolectada
                        var desc = _agentWizard.Description ?? "";
                        var scope = _agentWizard.Scope == "global" ? "global" : "kb";
                        var triggers = _agentWizard.Triggers.Count > 0
                            ? string.Join(", ", _agentWizard.Triggers.Distinct())
                            : "on_create";
                        var objTypes = _agentWizard.ObjectTypes.Count > 0
                            ? $"[{string.Join(", ", _agentWizard.ObjectTypes.Distinct())}]"
                            : "[]";
                        var deps = _agentWizard.DependsOn.Count > 0 && !_agentWizard.DependsOn.Any(d => d == "ninguno")
                            ? $"\ndepends_on: [{string.Join(", ", _agentWizard.DependsOn.Distinct())}]"
                            : "";

                        var fullDesc = $"Agente llamado {_agentWizard.Name}, alcance {scope}, " +
                            $"se dispara con trigger {triggers}" +
                            (objTypes != "[]" ? $" sobre objetos de tipo {objTypes}" : " sobre cualquier tipo de objeto") +
                            $". El código debe entregarse " + (_agentWizard.Commented ? "COMENTADO (commented: true)" : "ACTIVO sin comentar (commented: false)") +
                            $". Descripción: {desc}" +
                            (deps.Length > 0 ? $". Depende de los agentes: {_agentWizard.DependsOn[0]}" : "");

                        _agentWizard = null;
                        return HandleAgentWizardDirect(fullDesc, scope);

                    default:
                        _agentWizard = null;
                        return "Wizard cancelado.";
                }
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ProcessAgentWizardStep falló.", ex);
                _agentWizard = null;
                return "Error en el wizard: " + ex.Message;
            }
        }

        // Resuelve /agent list|on|off <índice> — nunca pasa por el LLM. El índice es la posición
        // 1..N en _agentLoader.All (mismo orden en que se cargaron: carpeta del plugin primero,
        // después la de la KB, alfabético dentro de cada una) — pedido explícito del usuario
        // (2026-07-21): invocar por índice, no por nombre, porque el nombre puede ser largo.
        // Válido mientras no cambie el set de archivos .md entre un /agent list y el on/off
        // siguiente (si cambia, un nuevo /agent list muestra los índices actualizados).
        private string HandleAgentToggleCommand(string action, string indexArg)
        {
            // Recarga bajo demanda: reescanea las dos carpetas de agentes (plugin + KB) en cada
            // invocacion de /agent, para que los .md creados con GeneXus ya corriendo se vean sin
            // reiniciar. Escaneo de pocos KB, comando manual y poco frecuente — costo despreciable.
            // Si falla, se conserva la instancia previa (mejor listar algo viejo que romper el comando).
            try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentToggleCommand (reload AgentLoader): " + ex.Message); }

            // Limpieza contra el escaneo fresco recién hecho arriba — ver PruneStaleAgentEnabledKeys.
            PruneStaleAgentEnabledKeys(_agentLoader?.All);

            if (string.IsNullOrEmpty(action))
                return "Comandos de /agent:<br>" +
                    "• <code>/agent list</code> — lista los agentes autónomos de esta KB con su índice y estado.<br>" +
                    "• <code>/agent on &lt;índice&gt;</code> — habilita el agente de ese índice.<br>" +
                    "• <code>/agent off &lt;índice&gt;</code> — deshabilita el agente de ese índice (no vuelve a dispararse hasta que lo reactives).<br>" +
                    "• <code>/agent new &lt;descripción&gt;</code> — crea un agente nuevo. Describí en palabras qué debe hacer y el LLM genera el archivo .md.<br>" +
                    "El índice es el número de la tabla que muestra <code>/agent list</code>, no el nombre del agente. " +
                    "También acepta una lista separada por coma (ej. <code>1,3,6</code>) o <code>all</code> para todos los agentes.";

            if (_agentLoader == null || _agentLoader.All.Count == 0)
                return "No hay agentes autónomos cargados en esta KB.";

            var agents = _agentLoader.All;

            if (action == "list")
                return BuildAgentListHtml(agents);

            bool enable = action == "on";
            var estado = enable ? "ON" : "OFF";

            if (string.IsNullOrWhiteSpace(indexArg))
                return $"Falta el índice. Usa /agent {action} &lt;índice&gt;, una lista (1,3,6) o all (1 a {agents.Count}).";

            var validos = new List<int>();
            var invalidos = new List<string>();

            if (indexArg.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 1; i <= agents.Count; i++) validos.Add(i);
            }
            else
            {
                var vistos = new HashSet<int>();
                foreach (var raw in indexArg.Split(','))
                {
                    var tok = raw.Trim();
                    if (tok.Length == 0) continue;
                    if (int.TryParse(tok, out int n) && n >= 1 && n <= agents.Count)
                    {
                        if (vistos.Add(n)) validos.Add(n);
                    }
                    else
                    {
                        invalidos.Add(tok);
                    }
                }
            }

            if (validos.Count == 0 && invalidos.Count == 0)
                return $"Falta el índice. Usa /agent {action} &lt;índice&gt;, una lista (1,3,6) o all (1 a {agents.Count}).";

            foreach (var idx in validos)
                SetAgentEnabled(agents[idx - 1].Name, enable);

            if (validos.Count == 0)
                return $"Ningún índice válido. Ignorado(s) (1 a {agents.Count}): {string.Join(", ", invalidos)}. Usa /agent list para ver los números.";

            var nombresValidos = string.Join(", ", validos.Select(i => "«" + agents[i - 1].Name + "»"));

            if (validos.Count == 1 && invalidos.Count == 0)
                return $"Agente «{agents[validos[0] - 1].Name}» ahora está {estado}.<br><br>" + BuildAgentListHtml(agents);

            if (invalidos.Count == 0)
                return $"{validos.Count} agentes ahora están {estado}: {nombresValidos}.<br><br>" + BuildAgentListHtml(agents);

            return $"{validos.Count} agente(s) ahora {estado}: {nombresValidos}. Ignorado(s) por no ser un índice válido (1 a {agents.Count}): {string.Join(", ", invalidos)}.<br><br>" + BuildAgentListHtml(agents);
        }

        // Tabla HTML de agentes con estado ON/OFF — usada por /agent list y como resumen al final
        // de on/off. El panel renderiza HTML, no markdown.
        private string BuildAgentListHtml(IReadOnlyList<AgentDefinition> agents)
        {
            var pluginKnowledgePath = ComputeKnowledgePath();
            var sb = new StringBuilder();
            sb.Append("<table><thead><tr><th>#</th><th>Agente</th><th>Alcance</th><th>Origen</th><th>Estado</th></tr></thead><tbody>");
            for (int i = 0; i < agents.Count; i++)
            {
                var on = IsAgentEnabled(agents[i].Name);
                var dotColor = on ? "#2ecc71" : "#e74c3c";
                var isGlobal = !string.IsNullOrEmpty(pluginKnowledgePath)
                    && !string.IsNullOrEmpty(agents[i].SourcePath)
                    && agents[i].SourcePath.StartsWith(pluginKnowledgePath, StringComparison.OrdinalIgnoreCase);
                // Mostrar SIEMPRE el estado ON/OFF, incluso cuando el agente es INVALID — antes
                // esta rama pisaba por completo el ON/OFF, así que alternar /agent on|off sobre un
                // agente inválido (el toggle en sí funciona igual, no depende de IsValid) nunca se
                // reflejaba en la tabla y parecía que el comando no hacía nada.
                var estadoOnOff = $"<span style=\"color:{dotColor};\">&#9679;</span> " + (on ? "ON" : "OFF");
                var estado = agents[i].IsValid
                    ? estadoOnOff
                    : $"<span style=\"color:#e67e22;\" title=\"{WebUtility.HtmlEncode(agents[i].InvalidReason ?? "")}\">&#9888; INVALID</span> ({estadoOnOff})";
                sb.Append("<tr><td>").Append(i + 1).Append("</td><td>")
                  .Append(WebUtility.HtmlEncode(agents[i].Name)).Append("</td><td>")
                  .Append(isGlobal ? "GLOBAL" : "KB").Append("</td><td>")
                  .Append(agents[i].Trigger == AgentTrigger.OnManual ? "Manual" : "Automático").Append("</td><td>")
                  .Append(estado)
                  .Append("</td></tr>");
            }
            sb.Append("</tbody></table>");
            return sb.ToString();
        }

        private string HandleAgentRunCommand(string agentName, string scope)
        {
            if (string.IsNullOrWhiteSpace(agentName))
            {
                var manualAgents = _agentLoader?.All
                    .Where(a => a.Trigger == AgentTrigger.OnManual)
                    .ToList();
                if (manualAgents == null || manualAgents.Count == 0)
                    return "No hay agentes manuales disponibles para ejecutar. Usa /agent list para ver todos los agentes.";

                _agentRunPicker = new AgentRunPickerState
                {
                    Agents = manualAgents,
                    Scope = string.IsNullOrWhiteSpace(scope) ? "kb" : scope
                };
                return "<b>Seleccioná el agente manual a ejecutar:</b><br><br>" +
                    BuildAgentRunPickerHtml(manualAgents) +
                    "<br>Ingresá el número del agente (1 a " + manualAgents.Count + ").";
            }

            if (_agentLoader == null || _agentLoader.All.Count == 0)
                return "No hay agentes cargados.";

            var agent = _agentLoader.All.FirstOrDefault(a =>
                string.Equals(a.Name, agentName, StringComparison.OrdinalIgnoreCase));
            if (agent == null)
                return $"Agente '{agentName}' no encontrado. Usa /agent list para ver los disponibles.";

            if (!agent.IsValid)
                return $"El agente '{agent.Name}' no es válido: {agent.InvalidReason}";

            if (!IsAgentEnabled(agent.Name))
                return $"El agente '{agent.Name}' está deshabilitado. Usa /agent on &lt;índice&gt; para habilitarlo.";

            if (_toolsWrapper == null)
                return "Motor de herramientas no disponible.";

            List<(string objName, string objType)> objetos = new List<(string, string)>();
            var tiposABuscar = (agent.ObjectTypes != null && agent.ObjectTypes.Count > 0)
                ? agent.ObjectTypes
                : GxBrain.Nexus.Tools.Tools.Registry.KbObjectPartRegistry.AllTypes;
            try
            {
                foreach (var tipoBuscado in tiposABuscar)
                {
                    var r = _toolsWrapper.Invoke("list_objects_by_type", new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "objectType", tipoBuscado },
                        { "maxResults", 10000 }
                    }, _session);
                    if (r?.Success != true || r.Data == null) continue;

                    var jo = Newtonsoft.Json.Linq.JObject.FromObject(r.Data);
                    var arr = jo["objects"] as Newtonsoft.Json.Linq.JArray;
                    if (arr == null) continue;

                    foreach (var o in arr)
                    {
                        var name = o["name"]?.ToString();
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        if (scope.StartsWith("module:", StringComparison.OrdinalIgnoreCase))
                        {
                            var mod = o["module"]?.ToString() ?? "";
                            var filter = scope.Substring(7).Trim();
                            if (!string.Equals(mod, filter, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        else if (scope.StartsWith("folder:", StringComparison.OrdinalIgnoreCase))
                        {
                            var fol = o["folder"]?.ToString() ?? "";
                            var filter = scope.Substring(7).Trim();
                            if (fol.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        }

                        objetos.Add((name, tipoBuscado));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] HandleAgentRunCommand: error listando objetos: {ex.Message}");
                return "Error al listar objetos de la KB: " + ex.Message;
            }

            if (objetos.Count == 0)
                return $"No se encontraron objetos que coincidan con el agente '{agent.Name}' (scope={scope}).";

            Log.Info($"[GxBrain] /agent run {agentName}: disparando sobre {objetos.Count} objeto(s).");
            foreach (var (objName, objType) in objetos)
                TriggerAgents(AgentTrigger.OnManual, objName, objType);

            return $"Agente <b>{WebUtility.HtmlEncode(agent.Name)}</b> disparado sobre {objetos.Count} objeto(s) (scope={scope}).<br>Se ejecutará en segundo plano.";
        }

        private string BuildAgentRunPickerHtml(List<AgentDefinition> agents)
        {
            var pluginKnowledgePath = ComputeKnowledgePath();
            var sb = new StringBuilder();
            sb.Append("<table><thead><tr><th>#</th><th>Agente</th><th>Alcance</th><th>Estado</th></tr></thead><tbody>");
            for (int i = 0; i < agents.Count; i++)
            {
                var on = IsAgentEnabled(agents[i].Name);
                var dotColor = on ? "#2ecc71" : "#e74c3c";
                var isGlobal = !string.IsNullOrEmpty(pluginKnowledgePath)
                    && !string.IsNullOrEmpty(agents[i].SourcePath)
                    && agents[i].SourcePath.StartsWith(pluginKnowledgePath, StringComparison.OrdinalIgnoreCase);
                // Mostrar SIEMPRE el estado ON/OFF, incluso cuando el agente es INVALID — antes
                // esta rama pisaba por completo el ON/OFF, así que alternar /agent on|off sobre un
                // agente inválido (el toggle en sí funciona igual, no depende de IsValid) nunca se
                // reflejaba en la tabla y parecía que el comando no hacía nada.
                var estadoOnOff = $"<span style=\"color:{dotColor};\">&#9679;</span> " + (on ? "ON" : "OFF");
                var estado = agents[i].IsValid
                    ? estadoOnOff
                    : $"<span style=\"color:#e67e22;\" title=\"{WebUtility.HtmlEncode(agents[i].InvalidReason ?? "")}\">&#9888; INVALID</span> ({estadoOnOff})";
                sb.Append("<tr><td>").Append(i + 1).Append("</td><td>")
                  .Append(WebUtility.HtmlEncode(agents[i].Name)).Append("</td><td>")
                  .Append(isGlobal ? "GLOBAL" : "KB").Append("</td><td>")
                  .Append(estado)
                  .Append("</td></tr>");
            }
            sb.Append("</tbody></table>");
            return sb.ToString();
        }

        internal string ProcessAgentRunPicker(string userInput)
        {
            if (_agentRunPicker == null)
                return "Selector de agente inactivo.";

            if (!int.TryParse(userInput.Trim(), out int idx) || idx < 1 || idx > _agentRunPicker.Agents.Count)
            {
                return "<span style=\"color:#e74c3c;\">Número inválido.</span> Ingresá un número entre 1 y " +
                    _agentRunPicker.Agents.Count + ".<br><br>" +
                    BuildAgentRunPickerHtml(_agentRunPicker.Agents);
            }

            var agent = _agentRunPicker.Agents[idx - 1];
            var scope = _agentRunPicker.Scope;
            _agentRunPicker = null;
            return HandleAgentRunCommand(agent.Name, scope);
        }

        private static readonly string[] _connectionErrorPatterns =
        {
            "error de conexión", "no se pudo conectar", "servidor no responde",
            "no responde", "conexión rechazada", "unable to connect",
            "connection error", "server.*not.*running", "mcp.*server.*down",
            "not accessible", "no está disponible", "servidor.*no está",
            "gxbrain.*no responde", "no se pudo establecer conexión",
            "herramientas.*no.*disponibles", "tools.*not.*available"
        };

        private static bool IsConnectionErrorConfabulation(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var lower = text.ToLowerInvariant();
            foreach (var pattern in _connectionErrorPatterns)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(lower, pattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
