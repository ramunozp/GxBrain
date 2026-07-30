using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // Pruebas de la corrida 2026-07-23_182253_paralelismo-agentes-y-anti-loop:
    // Tarea 1 (freno anti-bucle MarkAgentSelfApplied/UnmarkAgentSelfApplied/ShouldSkipSelfRetrigger)
    // y Tarea 3 (semáforo por objeto AcquireObjectAgentSlot/ReleaseObjectAgentSlot), ambos en
    // GxBrainCoordinator.Agents.cs.
    //
    // LIMITACIÓN VERIFICADA EN ESTA CORRIDA (no solo supuesta por corridas anteriores): se intentó
    // primero instanciar GxBrainCoordinator real (constructor público, trivial: solo exige
    // SessionContext != null — GxBrainCoordinator.cs línea 234) e invocar los 5 métodos nuevos por
    // reflexión, sin mocks del SDK. Al ejecutar, el .ctor real tira
    // System.IO.FileNotFoundException: 'Artech.Architecture.UI.Framework, Version=11.0.0.0...' —
    // aunque el cuerpo del constructor no usa ese ensamblado, GxBrainCoordinator es una clase
    // partial con inicializadores de campo de OTROS archivos (ej. GxBrainIePanel, McpHttpServer)
    // que sí referencian tipos de Artech; el compilador C# fusiona TODOS los inicializadores de
    // campo de la clase partial en un único cuerpo de constructor, y el CLR necesita resolver esos
    // tipos al invocar el .ctor — no alcanza con que el método puntual no toque el SDK. Confirma,
    // con evidencia nueva y no solo repetida de corridas anteriores, que GxBrainCoordinator no es
    // instanciable en este entorno de test sin los binarios de GeneXus/Artech.
    //
    // Por eso estas pruebas NO llaman al código de producción directamente. Reproducen, en clases
    // aisladas dentro de este archivo, el MISMO algoritmo que implementan los métodos reales
    // (verificado línea por línea contra GxBrainCoordinator.Agents.cs al momento de escribir este
    // archivo — ver comentarios de correspondencia en cada método). Esto valida la corrección del
    // patrón de concurrencia (refcount, orden acquire/release, ventana de tiempo, one-shot), pero
    // NO detecta un desvío futuro entre esta copia y el código real si alguien edita
    // GxBrainCoordinator.Agents.cs sin actualizar este archivo — limitación explícita, no oculta.
    [TestFixture]
    public class AgentConcurrencyGuardTests
    {
        // ── Réplica de Tarea 3 (RefCountedSemaphore + Acquire/ReleaseObjectAgentSlot) ────────────
        // Corresponde a GxBrainCoordinator.Agents.cs líneas 93-146.
        private sealed class RefCountedSemaphore
        {
            public readonly SemaphoreSlim Semaphore = new SemaphoreSlim(1, 1);
            public int RefCount;
        }

        private sealed class PerObjectAgentSemaphoreRegistry
        {
            private readonly Dictionary<string, RefCountedSemaphore> _map
                = new Dictionary<string, RefCountedSemaphore>(StringComparer.OrdinalIgnoreCase);
            private readonly object _lock = new object();

            public SemaphoreSlim Acquire(string objKey)
            {
                RefCountedSemaphore entry;
                lock (_lock)
                {
                    if (!_map.TryGetValue(objKey, out entry))
                    {
                        entry = new RefCountedSemaphore();
                        _map[objKey] = entry;
                    }
                    entry.RefCount++;
                }
                entry.Semaphore.Wait(); // fuera del lock, igual que AcquireObjectAgentSlot real
                return entry.Semaphore;
            }

            public void Release(string objKey)
            {
                lock (_lock)
                {
                    if (!_map.TryGetValue(objKey, out var entry)) return;
                    entry.Semaphore.Release();
                    entry.RefCount--;
                    if (entry.RefCount <= 0)
                    {
                        _map.Remove(objKey);
                        entry.Semaphore.Dispose();
                    }
                }
            }

            public bool ContainsKey(string objKey)
            {
                lock (_lock) { return _map.ContainsKey(objKey); }
            }
        }

        [Test]
        public void AcquireObjectAgentSlot_ObjetosDistintos_CorrenEnParalelo()
        {
            var reg = new PerObjectAgentSemaphoreRegistry();
            reg.Acquire("Transaction::A");

            var acquiredB = new ManualResetEventSlim(false);
            var task = Task.Run(() => { reg.Acquire("Transaction::B"); acquiredB.Set(); });

            var gotB = acquiredB.Wait(TimeSpan.FromSeconds(5));
            Assert.IsTrue(gotB, "Un agente sobre un objeto DISTINTO quedó bloqueado por el semáforo de otro objeto.");

            task.Wait(TimeSpan.FromSeconds(5));
            reg.Release("Transaction::A");
            reg.Release("Transaction::B");
        }

        [Test]
        public void AcquireObjectAgentSlot_MismoObjeto_SigueSerializado()
        {
            var reg = new PerObjectAgentSemaphoreRegistry();
            reg.Acquire("Transaction::Mismo");

            var acquiredSecond = new ManualResetEventSlim(false);
            var task = Task.Run(() => { reg.Acquire("Transaction::Mismo"); acquiredSecond.Set(); });

            var gotSecondEarly = acquiredSecond.Wait(TimeSpan.FromMilliseconds(500));
            Assert.IsFalse(gotSecondEarly, "Dos agentes sobre el MISMO objeto corrieron en paralelo — debían serializarse.");

            reg.Release("Transaction::Mismo");

            var gotSecondAfterRelease = acquiredSecond.Wait(TimeSpan.FromSeconds(5));
            Assert.IsTrue(gotSecondAfterRelease, "El segundo agente nunca pudo entrar tras liberar el primero.");

            task.Wait(TimeSpan.FromSeconds(5));
            reg.Release("Transaction::Mismo");
        }

        [Test]
        public void ReleaseObjectAgentSlot_SinWaitersRestantes_LimpiaLaEntradaDelDiccionario()
        {
            var reg = new PerObjectAgentSemaphoreRegistry();
            reg.Acquire("Transaction::Limpieza");
            reg.Release("Transaction::Limpieza");

            Assert.IsFalse(reg.ContainsKey("Transaction::Limpieza"),
                "La entrada del semáforo por objeto quedó huérfana tras liberarse sin waiters.");
        }

        [Test]
        public void AcquireObjectAgentSlot_DosWaitersSobreElMismoObjeto_RefCountNoRemuevePrematuramente()
        {
            var reg = new PerObjectAgentSemaphoreRegistry();
            const string objKey = "Transaction::RefCount";
            reg.Acquire(objKey); // primer holder

            var secondWaiting = new ManualResetEventSlim(false);
            var secondAcquired = new ManualResetEventSlim(false);
            var task = Task.Run(() =>
            {
                secondWaiting.Set();
                reg.Acquire(objKey); // queda esperando
                secondAcquired.Set();
            });
            secondWaiting.Wait(TimeSpan.FromSeconds(5));
            Thread.Sleep(200); // dar tiempo a que el segundo hilo quede realmente bloqueado en Wait()

            reg.Release(objKey); // libera el primero; RefCount pasa de 2 a 1 (no debe removerse)
            var gotSecond = secondAcquired.Wait(TimeSpan.FromSeconds(5));
            Assert.IsTrue(gotSecond, "El segundo waiter nunca adquirió el semáforo tras la primera liberación.");

            task.Wait(TimeSpan.FromSeconds(5));
            reg.Release(objKey); // libera el segundo; RefCount llega a 0

            Assert.IsFalse(reg.ContainsKey(objKey),
                "La entrada quedó en el diccionario después de que ambos holders liberaron.");
        }

        // ── Réplica de Tarea 1 (Mark/Unmark/ShouldSkipSelfRetrigger) ─────────────────────────────
        // Corresponde a GxBrainCoordinator.Agents.cs líneas 161-218.
        private sealed class SelfAppliedGuard
        {
            private readonly Dictionary<string, Dictionary<string, long>> _guard
                = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
            private readonly object _lock = new object();
            private const long WindowMs = 30000;

            public void Mark(string agentName, string objKey)
            {
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                lock (_lock)
                {
                    if (!_guard.TryGetValue(objKey, out var map))
                    {
                        map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        _guard[objKey] = map;
                    }
                    map[agentName ?? string.Empty] = nowMs;
                }
            }

            public void Unmark(string agentName, string objKey)
            {
                lock (_lock)
                {
                    if (!_guard.TryGetValue(objKey, out var map)) return;
                    map.Remove(agentName ?? string.Empty);
                    if (map.Count == 0) _guard.Remove(objKey);
                }
            }

            public bool ShouldSkip(string agentName, string objKey)
            {
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                lock (_lock)
                {
                    if (!_guard.TryGetValue(objKey, out var map)) return false;
                    if (!map.TryGetValue(agentName ?? string.Empty, out var ts)) return false;
                    map.Remove(agentName ?? string.Empty);
                    if (map.Count == 0) _guard.Remove(objKey);
                    return (nowMs - ts) <= WindowMs;
                }
            }

            // Solo para pruebas: inyecta una marca con timestamp arbitrario (simula el paso del tiempo
            // sin depender de Thread.Sleep de 30+ segundos reales).
            public void MarkWithTimestamp(string agentName, string objKey, long tsUnixMs)
            {
                lock (_lock)
                {
                    if (!_guard.TryGetValue(objKey, out var map))
                    {
                        map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        _guard[objKey] = map;
                    }
                    map[agentName ?? string.Empty] = tsUnixMs;
                }
            }

            public bool ContainsKey(string objKey)
            {
                lock (_lock) { return _guard.ContainsKey(objKey); }
            }
        }

        [Test]
        public void ShouldSkipSelfRetrigger_TrasMark_DevuelveTrueUnaSolaVez()
        {
            var g = new SelfAppliedGuard();
            g.Mark("revisor-buenas-practicas-performance", "Transaction::TarjetaCliente");

            Assert.IsTrue(g.ShouldSkip("revisor-buenas-practicas-performance", "Transaction::TarjetaCliente"),
                "La marca recién puesta debía saltear el primer disparo (freno anti-bucle).");
            Assert.IsFalse(g.ShouldSkip("revisor-buenas-practicas-performance", "Transaction::TarjetaCliente"),
                "La marca debía consumirse one-shot — un segundo chequeo no debe volver a saltear.");
        }

        [Test]
        public void ShouldSkipSelfRetrigger_OtroAgenteSobreElMismoObjeto_NoSeSaltea()
        {
            var g = new SelfAppliedGuard();
            g.Mark("agente-A", "Transaction::X");

            Assert.IsFalse(g.ShouldSkip("agente-B", "Transaction::X"),
                "El freno anti-bucle de un agente no debe afectar a OTRO agente sobre el mismo objeto.");
        }

        [Test]
        public void ShouldSkipSelfRetrigger_MismoAgenteOtroObjeto_NoSeSaltea()
        {
            var g = new SelfAppliedGuard();
            g.Mark("agente-A", "Transaction::X");

            Assert.IsFalse(g.ShouldSkip("agente-A", "Transaction::Y"),
                "El freno anti-bucle no debe afectar al mismo agente sobre un objeto DISTINTO.");
        }

        [Test]
        public void UnmarkAgentSelfApplied_Compensa_YaNoSeSalteaElSiguienteDisparo()
        {
            var g = new SelfAppliedGuard();
            g.Mark("agente-A", "Transaction::X");
            g.Unmark("agente-A", "Transaction::X"); // ej. flush.Applied == false

            Assert.IsFalse(g.ShouldSkip("agente-A", "Transaction::X"),
                "Tras compensar (Unmark) por una escritura que no aplicó nada, un on_modify genuino posterior no debe saltearse.");
        }

        [Test]
        public void ShouldSkipSelfRetrigger_MarcaExpirada_DevuelveFalseYLaRemueve()
        {
            var g = new SelfAppliedGuard();
            var staleTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60000; // 60s atrás (> ventana de 30s)
            g.MarkWithTimestamp("agente-A", "Transaction::X", staleTs);

            Assert.IsFalse(g.ShouldSkip("agente-A", "Transaction::X"),
                "Una marca fuera de la ventana de 30s no debe saltear el disparo.");
            Assert.IsFalse(g.ContainsKey("Transaction::X"),
                "Una marca expirada consultada debe removerse (no queda colgada).");
        }

        [Test]
        public void MarkAgentSelfApplied_NoAfectaAOtrosAgentesEnElMismoObjeto()
        {
            var g = new SelfAppliedGuard();
            g.Mark("auditor-datos-sensibles", "Transaction::TarjetaCliente");
            g.Mark("inyector-aislamiento-tenant", "Transaction::TarjetaCliente");

            Assert.IsTrue(g.ShouldSkip("auditor-datos-sensibles", "Transaction::TarjetaCliente"),
                "El primer agente marcado debía saltear su propio auto-disparo.");
            Assert.IsTrue(g.ShouldSkip("inyector-aislamiento-tenant", "Transaction::TarjetaCliente"),
                "El segundo agente marcado sobre el mismo objeto debía saltear su propio auto-disparo, de forma independiente.");
        }
    }
}
