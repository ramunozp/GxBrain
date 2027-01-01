using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Runner;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        private static readonly GxLogger CoordLog = GxLogger.For<GxBrainCoordinator>();

        private readonly AgentPlanCoordinator _coord = new AgentPlanCoordinator();
        private AgentServePool _agentServePool = null;   // GX16: nunca se asigna (sin motor de agentes)

        private void CancelRunningAgentsForPlan(IReadOnlyList<string> objKeysToCancel)
        {
            if (objKeysToCancel == null || objKeysToCancel.Count == 0) return;
            foreach (var objKey in objKeysToCancel)
            {
                try
                {
                    if (_activeBackgroundAgentByObject.TryGetValue(objKey, out var agentName))
                    {
                        CoordLog.Info($"[Coord] Cancelando agente '{agentName}' corriendo sobre '{objKey}' por inicio de plan.");
                        _agentLlmClient?.CancelRun(objKey);
                    }
                }
                catch (Exception ex) { CoordLog.Warn($"[Coord] CancelRunningAgentsForPlan '{objKey}': {ex.Message}"); }
            }
        }

        private void DispatchDeferredAgentsFromCoordinator()
        {
            var toDispatch = _coord.OnPlanEnded();
            if (toDispatch.Count == 0) return;

            // Mismo gate que TriggerAgents (ver AreAgentsEnabled) — sin este chequeo, los
            // agentes diferidos de una sesión anterior se re-despachaban directo por aquí, sin pasar
            // por TriggerAgents, ignorando el "no correr hasta Iniciar chat" (caso: click en Nueva
            // sesión, que llama a este método para liberar agentes que habían quedado en espera).
            if (!AreAgentsEnabled())
            {
                CoordLog.Info($"[Coord] {toDispatch.Count} agente(s) diferido(s) descartado(s) — el chat no se inició en esta sesión y no hay actividad reciente de un cliente MCP externo.");
                return;
            }

            CoordLog.Info($"[Coord] Despachando {toDispatch.Count} agente(s) diferido(s).");
            foreach (var d in toDispatch)
            {
                try
                {
                    var captured = d;
                    Task.Run(() =>
                    {
                        try { RunAgent(captured.Agent, captured.ObjName, captured.ObjType); }
                        catch (Exception ex) { Log.Error($"[GxBrain] Agente '{captured.Agent?.Name}' (re-despacho del coordinador) falló.", ex); }
                    });
                }
                catch (Exception ex) { CoordLog.Warn($"[Coord] DispatchDeferredAgentsFromCoordinator: {ex.Message}"); }
            }
        }

        private sealed class AgentServeSlot : IDisposable
        {
            public int Port;
            public OpenCodeServeRunner Runner;
            public OpenCodeHttpClient Client;
            public bool InUse;

            public void Dispose()
            {
                try { Client?.Dispose(); } catch (Exception ex) { CoordLog.Warn("[Coord] Dispose cliente de agente: " + ex.Message); }
                try { Runner?.Dispose(); } catch (Exception ex) { CoordLog.Warn("[Coord] Dispose serve de agente: " + ex.Message); }
            }
        }

        private sealed class AgentServePool
        {
            private readonly object _syncRoot = new object();
            private readonly List<AgentServeSlot> _slots;
            private readonly string _gxBrainDir;
            private readonly int _basePort;
            private readonly ILoginService _login;
            private int _nextIndex;

            // basePort+i era un literal fijo — IGUAL para todas las KBs, garantizando colisión (no
            // probabilística, siempre) apenas 2 KBs corrieran agentes de fondo a la vez. Cada slot
            // ahora prueba el puerto preferido y, si está ocupado, el SO asigna uno libre — excluyendo
            // los puertos que ya tomaron los slots anteriores de ESTE MISMO pool.
            public AgentServePool(string gxBrainDir, int basePort, int count, ILoginService login)
            {
                _login = login;
                _gxBrainDir = gxBrainDir;
                _basePort = basePort;
                _slots = new List<AgentServeSlot>(count);
                var claimed = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    int port = ResolvePreferredPort(_basePort + i, claimed);
                    claimed.Add(port);
                    _slots.Add(new AgentServeSlot { Port = port });
                }
                CoordLog.Info($"[ServePool] Creado con {count} slot(s). Puertos: {string.Join(", ", _slots.Select(s => s.Port))}.");
            }

            public AgentServeSlot AcquireSlot(int timeoutMs)
            {
                var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                AgentServeSlot slot = null;
                lock (_syncRoot)
                {
                    while (true)
                    {
                        for (int i = 0; i < _slots.Count; i++)
                        {
                            int idx = (_nextIndex + i) % _slots.Count;
                            if (!_slots[idx].InUse)
                            {
                                slot = _slots[idx];
                                _nextIndex = (idx + 1) % _slots.Count;
                                slot.InUse = true;
                                break;
                            }
                        }
                        if (slot != null) break;

                        var remainingMs = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                        if (remainingMs <= 0) break;

                        if (!Monitor.Wait(_syncRoot, remainingMs))
                            break;
                    }
                }

                if (slot != null)
                {
                    var slotDir = Path.Combine(_gxBrainDir, ".agent-runtime", "slot" + slot.Port);
                    try
                    {
                        Directory.CreateDirectory(slotDir);
                        var masterConfig = Path.Combine(_gxBrainDir, "opencode.json");
                        if (File.Exists(masterConfig))
                            File.Copy(masterConfig, Path.Combine(slotDir, "opencode.json"), overwrite: true);
                    }
                    catch (Exception ex)
                    {
                        CoordLog.Warn($"[ServePool] No se pudo preparar directorio aislado del slot {slot.Port}: {ex.Message}. Se usa el directorio compartido de la KB.");
                        slotDir = _gxBrainDir;
                    }

                    if (slot.Runner != null)
                    {
                        try { slot.Client?.Dispose(); } catch (Exception ex) { CoordLog.Warn($"[ServePool] Dispose client previo slot {slot.Port}: {ex.Message}"); }
                        try { slot.Runner?.Dispose(); } catch (Exception ex) { CoordLog.Warn($"[ServePool] Dispose runner previo slot {slot.Port}: {ex.Message}"); }
                    }
                    slot.Runner = new OpenCodeServeRunner(login: _login);
                    slot.Runner.SetPort(slot.Port);
                    slot.Client = new OpenCodeHttpClient(slot.Runner, null, slotDir);
                    CoordLog.Info($"[ServePool] Slot puerto {slot.Port} adquirido.");
                }
                else
                {
                    CoordLog.Warn("[ServePool] Timeout: todos los slots ocupados.");
                }

                return slot;
            }

            public void ReleaseSlot(AgentServeSlot slot)
            {
                if (slot == null) return;
                try { slot.Runner?.Stop(); }
                catch (Exception ex) { CoordLog.Warn($"[ServePool] Stop slot puerto {slot.Port}: {ex.Message}"); }

                lock (_syncRoot)
                {
                    slot.InUse = false;
                    Monitor.PulseAll(_syncRoot);
                }
                CoordLog.Info($"[ServePool] Slot puerto {slot.Port} liberado.");
            }

            public void CancelAllRuns()
            {
                foreach (var slot in Snapshot()) slot.Client?.CancelAllRuns();
            }

            public void StopAll()
            {
                foreach (var slot in Snapshot())
                {
                    try { slot.Runner?.Stop(); }
                    catch (Exception ex) { CoordLog.Warn($"[ServePool] Stop slot puerto {slot.Port}: {ex.Message}"); }
                }
            }

            private AgentServeSlot[] Snapshot()
            {
                lock (_syncRoot) { return _slots.ToArray(); }
            }

            public void DisposeAll()
            {
                lock (_syncRoot)
                {
                    foreach (var slot in _slots)
                    {
                        try { slot.Dispose(); } catch (Exception ex) { CoordLog.Warn("[Coord] Dispose slot de agente: " + ex.Message); }
                    }
                    _slots.Clear();
                }
            }
        }

        private sealed class AgentPlanCoordinator
        {
            private readonly object _syncRoot = new object();

            private int _activePlanCount;

            private readonly Dictionary<string, List<DeferredAgentRun>> _deferredByObjKey
                = new Dictionary<string, List<DeferredAgentRun>>(StringComparer.OrdinalIgnoreCase);

            private readonly HashSet<string> _runningObjKeys
                = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public bool HasActivePlan
            {
                get { lock (_syncRoot) { return _activePlanCount > 0; } }
            }

            public int ActivePlanCount
            {
                get { lock (_syncRoot) { return _activePlanCount; } }
            }

            public int DeferredCount
            {
                get { lock (_syncRoot) { return _deferredByObjKey.Values.Sum(v => v.Count); } }
            }

            public bool TryDispatchAgent(AgentDefinition agent, string objType, string objName)
            {
                var objKey = AgentKeyOf(objType, objName);
                lock (_syncRoot)
                {
                    if (_activePlanCount > 0)
                    {
                        EnqueueLocked(agent, objType, objName, objKey);
                        CoordLog.Info($"[Coord] Agente '{agent.Name}' diferido — plan activo (count={_activePlanCount}) sobre {objType}:{objName}.");
                        return false;
                    }

                    if (_runningObjKeys.Contains(objKey))
                    {
                        EnqueueLocked(agent, objType, objName, objKey);
                        CoordLog.Info($"[Coord] Agente '{agent.Name}' diferido — otro agente ya corre sobre {objType}:{objName}.");
                        return false;
                    }

                    return true;
                }
            }

            private void EnqueueLocked(AgentDefinition agent, string objType, string objName, string objKey)
            {
                if (!_deferredByObjKey.TryGetValue(objKey, out var list))
                {
                    list = new List<DeferredAgentRun>();
                    _deferredByObjKey[objKey] = list;
                }

                if (list.Any(d => string.Equals(d.Agent?.Name, agent?.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    CoordLog.Info($"[Coord] Agente '{agent.Name}' ya diferido para {objType}:{objName} — no se duplica.");
                    return;
                }

                list.Add(new DeferredAgentRun { Agent = agent, ObjType = objType, ObjName = objName });
            }

            // /agent off: quita las corridas diferidas del agente (en cualquier objeto). Devuelve cuántas quitó.
            public int RemoveDeferredFor(string agentName)
            {
                var removed = 0;
                lock (_syncRoot)
                {
                    foreach (var key in _deferredByObjKey.Keys.ToList())
                    {
                        removed += _deferredByObjKey[key].RemoveAll(d => string.Equals(d.Agent?.Name, agentName, StringComparison.OrdinalIgnoreCase));
                        if (_deferredByObjKey[key].Count == 0) _deferredByObjKey.Remove(key);
                    }
                }
                return removed;
            }

            public void OnAgentStarted(string objKey)
            {
                lock (_syncRoot) { _runningObjKeys.Add(objKey); }
            }

            public void OnAgentFinished(string objKey)
            {
                lock (_syncRoot) { _runningObjKeys.Remove(objKey); }
            }

            public IReadOnlyList<string> OnPlanStarted(IReadOnlyList<string> planObjKeys)
            {
                List<string> objectsToCancel;
                lock (_syncRoot)
                {
                    _activePlanCount++;
                    CoordLog.Info($"[Coord] Plan iniciado — activePlanCount={_activePlanCount}.");

                    objectsToCancel = planObjKeys
                        ?.Where(k => _runningObjKeys.Contains(k))
                        .ToList() ?? new List<string>();

                    if (objectsToCancel.Count > 0)
                        CoordLog.Info($"[Coord] Plan iniciado: {objectsToCancel.Count} agente(s) corriendo sobre objetos del plan — se cancelarán.");
                }

                return objectsToCancel;
            }

            public List<DeferredAgentRun> OnPlanEnded()
            {
                List<DeferredAgentRun> toDispatch;
                lock (_syncRoot)
                {
                    if (_activePlanCount > 0)
                        _activePlanCount--;
                    CoordLog.Info($"[Coord] Plan finalizado — activePlanCount={_activePlanCount}.");

                    if (_activePlanCount > 0)
                        return new List<DeferredAgentRun>();

                    toDispatch = new List<DeferredAgentRun>();
                    foreach (var kv in _deferredByObjKey)
                        toDispatch.AddRange(kv.Value);
                    _deferredByObjKey.Clear();
                    CoordLog.Info($"[Coord] Sin planes activos — liberando {toDispatch.Count} agente(s) diferido(s).");
                }

                return toDispatch;
            }
        }
    }
}
