using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Pila de operaciones inversas. Ante un fallo de ejecución, las deshace en orden inverso
    /// (LIFO) invocando las tools de compensación.
    /// </summary>
    public class RollbackManager
    {
        private static readonly GxLogger Log = GxLogger.For<RollbackManager>();

        private readonly Stack<RollbackEntry> _stack = new Stack<RollbackEntry>();

        public int Count => _stack.Count;

        public void Push(RollbackEntry entry)
        {
            if (entry == null) return;
            _stack.Push(entry);
            Log.Debug($"[Rollback] Push: {entry.Description ?? entry.Tool} (stack={_stack.Count}).");
        }

        public int RollbackAll(SessionContext session, IGxToolsWrapper tools)
        {
            int count = 0;
            Log.Info($"[Rollback] Iniciando rollback de {_stack.Count} operación(es).");

            while (_stack.Count > 0)
            {
                var entry = _stack.Pop();
                try
                {
                    Log.Info($"[Rollback] Deshaciendo: {entry.Description ?? entry.Tool}.");
                    var result = tools.Invoke(entry.Tool, entry.Parameters, session);
                    if (!result.Success)
                        Log.Warn($"[Rollback] '{entry.Tool}' retornó error: {result.Error}");
                    count++;
                }
                catch (Exception ex)
                {
                    Log.Error($"[Rollback] Excepción al deshacer '{entry.Tool}'.", ex);
                }
            }

            Log.Info($"[Rollback] Completado: {count} operación(es) deshecha(s).");
            return count;
        }

        public void Clear() => _stack.Clear();

        /// <summary>Guarda el estado actual de la pila como checkpoint. Devuelve el stack count actual.</summary>
        public int SaveCheckpoint() => _stack.Count;

        /// <summary>
        /// Deshace operaciones hasta volver al checkpoint (stack count guardado).
        /// Popea y ejecuta las tools de compensación de las entradas agregadas DESPUÉS del checkpoint.
        /// </summary>
        public int RollbackToCheckpoint(int checkpoint, SessionContext session, IGxToolsWrapper tools)
        {
            int count = 0;
            Log.Info($"[Rollback] RollbackToCheckpoint: deshacer de {_stack.Count} a {checkpoint} ({_stack.Count - checkpoint} op).");
            while (_stack.Count > checkpoint)
            {
                var entry = _stack.Pop();
                try
                {
                    Log.Info($"[Rollback] Deshaciendo (checkpoint): {entry.Description ?? entry.Tool}.");
                    var result = tools.Invoke(entry.Tool, entry.Parameters, session);
                    if (!result.Success)
                        Log.Warn($"[Rollback] '{entry.Tool}' retornó error: {result.Error}");
                    count++;
                }
                catch (Exception ex)
                {
                    Log.Error($"[Rollback] Excepción al deshacer '{entry.Tool}'.", ex);
                }
            }
            Log.Info($"[Rollback] RollbackToCheckpoint completado: {count} op(s) deshechas.");
            return count;
        }

        public IReadOnlyList<RollbackEntry> Peek() => new List<RollbackEntry>(_stack).AsReadOnly();
    }
}
