using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Pila de operaciones inversas. Ante un fallo de ejecución, las deshace en orden inverso
    /// (LIFO) invocando las tools de compensación.
    /// <para><see cref="SyncRoot"/> excluye entre sí la ejecución de un plan y el rollback: ambos escriben en
    /// la KB. La pila tiene su propio candado, que nunca se retiene durante I/O, para que consultar
    /// <see cref="Count"/> o guardar un checkpoint no espere a que termine una ejecución.</para>
    /// </summary>
    public class RollbackManager
    {
        private static readonly GxLogger Log = GxLogger.For<RollbackManager>();

        private const int MaxUndoPasses = 5;

        private readonly Stack<RollbackEntry> _stack = new Stack<RollbackEntry>();
        private readonly object _stackLock = new object();
        private int _pendingCancels;
        private int _cancelGeneration;
        private int _pendingGlobalCancels;
        private int _globalCancelGeneration;
        // Lo que no se pudo deshacer: fuera de la pila (no altera los checkpoints) para reintentarlo al abortar
        // su corrida.
        private readonly List<RollbackEntry> _failed = new List<RollbackEntry>();
        private volatile string _activeOwner;

        /// <summary>Marca de las escrituras ajenas al plan de fases (agentes autónomos): abortarlo no las deshace.</summary>
        public const string OutsidePlan = "";

        /// <summary>Corrida del plan de fases activa (null = ninguna). La fija PhaseOrchestrator.</summary>
        public string ActiveOwner { get => _activeOwner; set => _activeOwner = value; }

        /// <summary>Candado de escritura en la KB: lo retienen la ejecución de un plan y el rollback.</summary>
        public object SyncRoot { get; } = new object();

        /// <summary>true mientras un rollback espera o está deshaciendo: la ejecución en curso debe detenerse.</summary>
        public bool CancelRequested => Volatile.Read(ref _pendingCancels) > 0;

        /// <summary>Cambia con cada cancelación: detecta una pedida mientras se esperaba el candado.</summary>
        public int CancelGeneration => Volatile.Read(ref _cancelGeneration);

        /// <summary>Estado de cancelación para una ejecución: las ajenas al plan ignoran el abort de fases.</summary>
        public bool IsCancelRequested(string owner)
            => owner == OutsidePlan ? Volatile.Read(ref _pendingGlobalCancels) > 0 : CancelRequested;

        public int CancelGenerationFor(string owner)
            => owner == OutsidePlan ? Volatile.Read(ref _globalCancelGeneration) : CancelGeneration;

        public int Count { get { lock (_stackLock) return _stack.Count; } }

        public void Push(RollbackEntry entry)
        {
            if (entry == null) return;
            if (entry.Owner == null) entry.Owner = ActiveOwner;
            int size;
            lock (_stackLock) { _stack.Push(entry); size = _stack.Count; }
            Log.Debug($"[Rollback] Push: {entry.Description ?? entry.Tool} (stack={size}).");
        }

        public int RollbackAll(SessionContext session, IGxToolsWrapper tools)
        {
            Log.Info($"[Rollback] Iniciando rollback de {Count} operación(es).");
            int count = RollbackToCheckpoint(0, session, tools, out _);
            Log.Info($"[Rollback] Completado: {count} operación(es) deshecha(s).");
            return count;
        }

        public void Clear() { lock (_stackLock) { _stack.Clear(); _failed.Clear(); } }

        /// <summary>Guarda el estado actual de la pila como checkpoint. Devuelve el stack count actual.</summary>
        public int SaveCheckpoint() => Count;

        /// <summary>
        /// Deshace operaciones hasta volver al checkpoint (stack count guardado).
        /// Popea y ejecuta las tools de compensación de las entradas agregadas DESPUÉS del checkpoint.
        /// </summary>
        public int RollbackToCheckpoint(int checkpoint, SessionContext session, IGxToolsWrapper tools)
            => RollbackToCheckpoint(checkpoint, session, tools, out _);

        /// <param name="failed">Lo que no se pudo deshacer (descripción y error de cada entrada).</param>
        public int RollbackToCheckpoint(int checkpoint, SessionContext session, IGxToolsWrapper tools,
            out IReadOnlyList<string> failed)
            => RollbackToCheckpoint(checkpoint, session, tools, out failed, null);

        /// <param name="owner">Si no es null, solo se deshacen las entradas de esa corrida; el resto queda.</param>
        public int RollbackToCheckpoint(int checkpoint, SessionContext session, IGxToolsWrapper tools,
            out IReadOnlyList<string> failed, string owner)
        {
            lock (SyncRoot)
            {
                Log.Info($"[Rollback] RollbackToCheckpoint: deshacer de {Count} a {checkpoint}.");
                int count = UndoDownTo(checkpoint, session, tools, owner, out failed);
                Log.Info($"[Rollback] RollbackToCheckpoint completado: {count} op(s) deshechas, {failed.Count} sin deshacer.");
                return count;
            }
        }

        /// <summary>
        /// Pide detener la ejecución en curso, espera a que termine su acción actual y deshace hasta el
        /// checkpoint. Bloquea: no llamar desde el hilo de UI.
        /// </summary>
        public int CancelAndRollbackTo(int checkpoint, SessionContext session, IGxToolsWrapper tools,
            out IReadOnlyList<string> failed, string owner = null)
        {
            bool global = owner == null;
            if (global)
            {
                Interlocked.Increment(ref _pendingGlobalCancels);
                Interlocked.Increment(ref _globalCancelGeneration);
            }
            Interlocked.Increment(ref _pendingCancels);
            Interlocked.Increment(ref _cancelGeneration);
            try
            {
                return RollbackToCheckpoint(checkpoint, session, tools, out failed, owner);
            }
            finally
            {
                Interlocked.Decrement(ref _pendingCancels);
                if (global) Interlocked.Decrement(ref _pendingGlobalCancels);
            }
        }

        // Deshace en orden inverso (LIFO) hasta dejar la pila en 'checkpoint'. Las entradas Deferred
        // (borrar atributos y subtipos creados por el plan) se ejecutan al final, también en orden inverso:
        // así un atributo se borra cuando ya no queda ninguna Transaction del plan que lo use.
        // Las que fallan se reintentan en pasadas extra mientras alguna avance.
        private int UndoDownTo(int checkpoint, SessionContext session, IGxToolsWrapper tools, string owner,
            out IReadOnlyList<string> failed)
        {
            var popped = new List<RollbackEntry>();
            lock (_stackLock)
            {
                var foreign = new Stack<RollbackEntry>();
                while (_stack.Count > checkpoint)
                {
                    var entry = _stack.Pop();
                    if (owner == null || entry.Owner == owner) popped.Add(entry);
                    else foreign.Push(entry);
                }
                while (foreign.Count > 0) _stack.Push(foreign.Pop());
                // Al abortar una corrida se reintenta lo que antes no se pudo deshacer de ella.
                if (owner != null)
                {
                    popped.InsertRange(0, _failed.Where(e => e.Owner == owner));
                    _failed.RemoveAll(e => e.Owner == owner);
                }
            }

            // Índice en 'popped': mayor = registrada antes (más antigua).
            var pending = Enumerable.Range(0, popped.Count).OrderBy(i => popped[i].Deferred).ToList();
            var errors = new Dictionary<int, string>();
            var undone = new List<int>();

            for (int pass = 0; pass < MaxUndoPasses && pending.Count > 0; pass++)
            {
                var still = new List<int>();
                bool progress = false;
                foreach (var i in pending)
                {
                    // Reintentar fuera de orden no debe pisar lo que una entrada más antigua ya restauró.
                    if (pass > 0 && IsSuperseded(popped, i, undone)) { progress = true; continue; }
                    switch (Undo(popped[i], session, tools, out var error))
                    {
                        case UndoOutcome.Undone: undone.Add(i); progress = true; break;
                        case UndoOutcome.NothingToDo: progress = true; break;
                        default: errors[i] = error; still.Add(i); break;
                    }
                }
                pending = still;
                if (!progress) break;
            }

            failed = pending
                .Where(i => !popped[i].BestEffort && !IsSuperseded(popped, i, undone))
                .Select(i => $"{popped[i].Description ?? popped[i].Tool}: {errors[i]}")
                .ToList();
            lock (_stackLock)
                _failed.AddRange(pending.Where(i => !popped[i].BestEffort && !IsSuperseded(popped, i, undone))
                    .Select(i => popped[i]));
            foreach (var f in failed)
                Log.Error($"[Rollback] No se pudo deshacer: {f}");
            return undone.Count;
        }

        // true si una entrada más antigua ya deshecha deja sin efecto a esta: borró el objeto entero, o
        // restauró el contenido de la misma part.
        private static bool IsSuperseded(List<RollbackEntry> popped, int index, List<int> undone)
        {
            var entry = popped[index];
            var name = Param(entry, "objectName");
            if (name == null) return false;
            return undone.Any(i =>
            {
                if (i <= index) return false;
                var older = popped[i];
                if (!SameText(Param(older, "objectName"), name)
                    || !SameText(Param(older, "objectType"), Param(entry, "objectType"))) return false;
                if (older.Tool == "delete_object") return true;
                return older.Tool == "set_part_content" && entry.Tool == "set_part_content"
                    && SameText(Param(older, "partName"), Param(entry, "partName"));
            });
        }

        private static bool SameText(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Param(RollbackEntry entry, string key)
            => entry.Parameters != null && entry.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;

        private enum UndoOutcome { Undone, NothingToDo, Failed }

        private static UndoOutcome Undo(RollbackEntry entry, SessionContext session, IGxToolsWrapper tools,
            out string error)
        {
            error = null;
            if (entry.Irreversible)
            {
                error = "no es reversible automáticamente";
                return UndoOutcome.Failed;
            }
            try
            {
                Log.Info($"[Rollback] Deshaciendo: {entry.Description ?? entry.Tool}.");
                var result = tools.Invoke(entry.Tool, entry.Parameters, session);
                if (result.Success) return UndoOutcome.Undone;
                error = result.Error;
                Log.Warn($"[Rollback] '{entry.Tool}' retornó error: {result.Error}");
                if (entry.Tool == "delete_object" && IsAbsent(entry, session, tools)) return UndoOutcome.NothingToDo;
                return UndoOutcome.Failed;
            }
            catch (Exception ex)
            {
                Log.Error($"[Rollback] Excepción al deshacer '{entry.Tool}'.", ex);
                error = ex.Message;
                return UndoOutcome.Failed;
            }
        }

        // Un borrado que falla porque el objeto no existe (la acción nunca llegó a crearlo) no es un fallo.
        private static bool IsAbsent(RollbackEntry entry, SessionContext session, IGxToolsWrapper tools)
        {
            var check = tools.Invoke("check_object_exists", new Dictionary<string, object>
            {
                { "objectName", Param(entry, "objectName") },
                { "objectType", Param(entry, "objectType") }
            }, session);
            if (check?.Success != true || check.Data == null) return false;
            return Newtonsoft.Json.Linq.JObject.FromObject(check.Data)["exists"]?.ToString() == bool.FalseString;
        }

        public IReadOnlyList<RollbackEntry> Peek()
        {
            lock (_stackLock) return new List<RollbackEntry>(_stack).AsReadOnly();
        }
    }
}
