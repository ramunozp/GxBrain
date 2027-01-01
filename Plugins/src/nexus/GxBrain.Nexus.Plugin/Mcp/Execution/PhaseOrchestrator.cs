using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    public class PhaseOrchestrator
    {
        private static readonly GxLogger Log = GxLogger.For<PhaseOrchestrator>();

        // Este estado se toca desde varios caminos concurrentes de verdad: el click del botón del chat,
        // un apply_plan disparado en vivo por el modelo (hilo de McpHttpServer) mientras la llamada de la
        // fase actual todavía sigue esperando su respuesta final (hilo de ExecuteNextPhase), y el rechazo
        // de un diff. Sin lock, dos de estos caminos pisándose podían corromper _currentIndex o duplicar/
        // perder entradas en _appliedSummaries — la carrera del bug #17 fue exactamente este tipo de cosa.
        private readonly object             _lock = new object();
        private readonly RollbackManager    _rollback;
        private List<PhaseDefinition>       _phases;
        private int                          _currentIndex;
        private readonly List<string>        _appliedSummaries = new List<string>();
        private int                          _globalCheckpoint;
        private string                       _origin;
        private string                       _runId;

        // Token único por CORRIDA de fases (se regenera en cada StartPhases). GxBrainCoordinator lo usa
        // para armar el SessionId de opencode de cada fase — sin esto, "Fase 1" de un pedido de hoy y
        // "Fase 1" de un pedido de la semana pasada comparten la MISMA sesión de opencode (la clave era
        // solo chatSessionId + número de fase), así que el modelo heredaba el historial completo de la
        // fase 1 vieja al arrancar una fase 1 nueva de un pedido totalmente distinto (bug real, reportado
        // por el usuario: "el modelo se confundió con la fase 1 de una modificación anterior").
        public string RunId
        {
            get { lock (_lock) { return _runId; } }
        }

        public bool IsActive
        {
            get { lock (_lock) { return _phases != null && _currentIndex < _phases.Count; } }
        }

        public PhaseDefinition CurrentPhase
        {
            get { lock (_lock) { return (_phases != null && _currentIndex < _phases.Count) ? _phases[_currentIndex] : null; } }
        }

        public int CurrentPhaseIndex
        {
            get { lock (_lock) { return _currentIndex + 1; } }
        }

        public int TotalPhases
        {
            get { lock (_lock) { return _phases?.Count ?? 0; } }
        }

        public string Origin
        {
            get { lock (_lock) { return _origin; } }
        }

        /// <summary>Devuelve true mientras rige el modo solo lectura: el rollback no escribe y se conserva el estado.</summary>
        public Func<bool> ReadOnly { get; set; }

        /// <summary>Resúmenes de las fases ya aplicadas en esta corrida (lo que queda en la KB si no se deshace).</summary>
        public IReadOnlyList<string> AppliedSummaries
        {
            get { lock (_lock) { return _appliedSummaries.ToList(); } }
        }

        // Unión de los ObjectNames de TODAS las fases del plan (no solo la fase actual) — usado por
        // IsObjectLockedByActivePlan para que un agente autónomo se posponga mientras el PLAN COMPLETO
        // siga activo, no solo mientras el objeto sea el de la fase en curso. Bug real (2026-07-24):
        // TryAdvancePhaseAfterApply avanza _currentIndex de forma sincrónica casi al mismo tiempo que
        // TriggerAgentsForAppliedActions dispara el agente en un hilo aparte (fire-and-forget) — para
        // cuando el agente llegaba a chequear el bloqueo, CurrentPhase ya era la fase siguiente y el
        // objeto de la fase recién aplicada dejaba de figurar como bloqueado, aunque quedaran fases
        // pendientes. Con esta lista completa, el objeto sigue bloqueado hasta que IsActive sea false.
        public IReadOnlyList<string> AllObjectNames
        {
            get
            {
                lock (_lock)
                {
                    if (_phases == null) return Array.Empty<string>();
                    var all = new List<string>();
                    foreach (var p in _phases)
                        if (p?.ObjectNames != null) all.AddRange(p.ObjectNames);
                    return all;
                }
            }
        }

        // Snapshot de TODAS las PhaseDefinition del plan (no solo la fase actual) — con esto se puede
        // liberar (ReleaseAgentsForPhase) cada fase del plan al cerrarlo, no solo la última tocada.
        // Bug real (2026-07-24, corrida siguiente a la de AllObjectNames): los 7 puntos donde el plan de
        // fases se cierra (última fase completada, fase rechazada por el usuario, fase cancelada, fase
        // sin acciones, fase abortada por excepción/parseo) solo liberaban los agentes en espera del
        // objeto de LA FASE QUE SE ESTABA CERRANDO en ese momento — nunca los de fases anteriores, que
        // con el fix de AllObjectNames ahora quedan bloqueados durante TODO el plan. Sin este snapshot
        // (tomado ANTES de Abort(), que vacía _phases), esas corridas pospuestas de fases anteriores
        // quedaban encoladas para siempre, sin liberarse jamás.
        public IReadOnlyList<PhaseDefinition> AllPhases
        {
            get
            {
                lock (_lock)
                {
                    if (_phases == null) return Array.Empty<PhaseDefinition>();
                    return _phases.ToList();
                }
            }
        }

        public PhaseOrchestrator(RollbackManager rollback)
        {
            _rollback = rollback ?? throw new ArgumentNullException(nameof(rollback));
        }

        public void StartPhases(List<PhaseDefinition> phases, string origin = "chat")
        {
            if (phases == null) throw new ArgumentNullException(nameof(phases));
            lock (_lock)
            {
                _phases           = phases;
                _currentIndex     = 0;
                _appliedSummaries.Clear();
                _globalCheckpoint = _rollback.SaveCheckpoint();
                _origin           = origin;
                _runId            = Guid.NewGuid().ToString("N").Substring(0, 8);
                _rollback.ActiveOwner = _runId;
                Log.Info($"[PhaseOrchestrator] Iniciando {phases.Count} fase(s) (origin={origin}). Checkpoint={_globalCheckpoint}. RunId={_runId}.");
            }
        }

        public int SavePhaseCheckpoint() => _rollback.SaveCheckpoint();

        public void MarkPhaseApplied(string summary)
        {
            lock (_lock)
            {
                var current = (_phases != null && _currentIndex < _phases.Count) ? _phases[_currentIndex] : null;
                var label = current != null ? $"Fase {current.Number}" : "Fase ?";
                _appliedSummaries.Add($"{label}: {summary ?? "aplicada"}");
                Log.Info($"[PhaseOrchestrator] {label} marcada como aplicada.");
            }
        }

        public bool AdvanceToNextPhase()
        {
            lock (_lock)
            {
                _currentIndex++;
                var active = _phases != null && _currentIndex < _phases.Count;
                if (!active)
                {
                    Log.Info("[PhaseOrchestrator] Todas las fases completadas.");
                    return false;
                }
                Log.Info($"[PhaseOrchestrator] Avanzando a fase {_currentIndex + 1}/{_phases.Count}.");
                return true;
            }
        }

        public int RollbackAllPhases(SessionContext session, IGxToolsWrapper tools)
            => RollbackAllPhases(session, tools, out _);

        /// <summary>Detiene la ejecución en curso y deshace las fases. Bloquea: no llamar desde el hilo de UI.</summary>
        /// <summary>
        /// Operaciones que GxBrain registró en esta corrida y que se podrían deshacer. Las fases hechas a mano no
        /// dejan ninguna: con 0, cancelar no tiene nada que deshacer.
        /// </summary>
        public int UndoableOperations
        {
            get
            {
                int checkpoint;
                lock (_lock) { checkpoint = _globalCheckpoint; }
                return Math.Max(0, _rollback.Count - checkpoint);
            }
        }

        public int RollbackAllPhases(SessionContext session, IGxToolsWrapper tools, out IReadOnlyList<string> failed)
        {
            // Solo lectura: deshacer sería escribir en la KB. Si GxBrain aplicó algo que se pueda deshacer en
            // esta corrida, no se deshace nada, no se toca el estado (checkpoint y fases aplicadas se conservan
            // para deshacerlas después) y se devuelve lo que queda aplicado. Si no aplicó nada, no hay nada que
            // conservar: el plan se cancela y lo que el usuario hizo a mano queda en su KB.
            // Se evalúa aquí para cubrir todos los llamadores (terminal, panel, nueva sesión).
            if (ReadOnly != null && ReadOnly())
            {
                if (UndoableOperations > 0)
                {
                    lock (_lock) { failed = _appliedSummaries.ToList(); }
                    Log.Warn("[PhaseOrchestrator] Abortar con solo lectura: no se deshace nada; el estado para deshacer se conserva.");
                    return 0;
                }

                lock (_lock)
                {
                    failed = new List<string>();
                    _phases = null;
                    _currentIndex = 0;
                    _appliedSummaries.Clear();
                    _origin = null;
                    _runId = null;
                    _rollback.ActiveOwner = null;
                }
                Log.Info("[PhaseOrchestrator] Cancelado con solo lectura: GxBrain no aplicó nada que deshacer; el plan se cierra.");
                return 0;
            }

            // RollbackToCheckpoint hace I/O real contra la KB — no se ejecuta dentro del lock (se
            // trabaría cualquier lectura de estado mientras dura), pero el checkpoint a usar y la
            // limpieza de estado sí quedan protegidos y son atómicos entre sí.
            int checkpoint;
            string runId;
            lock (_lock) { checkpoint = _globalCheckpoint; runId = _runId; }

            Log.Warn("[PhaseOrchestrator] Abortando: rollback de todas las fases aplicadas.");
            int appliedBefore;
            lock (_lock) { appliedBefore = _appliedSummaries.Count; }
            // Operaciones registradas de esta corrida (las fases hechas a mano no dejan ninguna).
            int undoable = Math.Max(0, _rollback.Count - checkpoint);
            // Solo lo de esta corrida: lo que agentes u otros planes escribieron después del checkpoint queda.
            int count = _rollback.CancelAndRollbackTo(checkpoint, session, tools, out failed, runId);

            // Alarma explícita (bug real, catastrófico, reproducido: el rollback deshacía 0 operaciones
            // pese a que había fases marcadas como aplicadas — el RollbackManager de ExecutionEngine
            // estaba desconectado de este, así que "se revirtieron N fases" mentía en silencio). Si vuelve
            // a pasar (ej. alguien reintroduce un RollbackManager local en otro punto de escritura), que
            // grite en el log en vez de reportar éxito silencioso — el usuario NO debe quedarse con
            // código a medio aplicar creyendo que se deshizo. Una fase hecha a mano no tiene operaciones
            // registradas: no es una alarma (ReadOnlyGate.RollbackAlertNeeded).
            if (ReadOnlyGate.RollbackAlertNeeded(appliedBefore, undoable, count))
                Log.Error($"[PhaseOrchestrator] ¡ALERTA! Se pidió revertir {appliedBefore} fase(s) aplicada(s) pero el rollback deshizo 0 operaciones. " +
                          "Los cambios de esas fases pueden seguir en la KB real pese al mensaje de 'revertido'. Revisar que todo camino de escritura use el MISMO RollbackManager compartido.");

            lock (_lock)
            {
                // Si mientras se esperaba arrancó otro plan, no se toca su estado.
                if (_runId == runId)
                {
                    _phases   = null;
                    _currentIndex = 0;
                    _appliedSummaries.Clear();
                    _origin = null;
                    _runId = null;
                    _rollback.ActiveOwner = null;
                }
            }
            return count;
        }

        public void Abort()
        {
            lock (_lock)
            {
                _phases = null;
                _currentIndex = 0;
                _appliedSummaries.Clear();
                _origin = null;
                _rollback.ActiveOwner = null;
            }
        }

        public string GetPreviousPhasesContext()
        {
            lock (_lock)
            {
                if (_appliedSummaries.Count == 0) return string.Empty;
                var sb = new StringBuilder();
                sb.AppendLine("=== Fases anteriores ya aplicadas ===");
                foreach (var s in _appliedSummaries)
                    sb.AppendLine("- " + s);
                sb.AppendLine("=== Fin contexto fases anteriores ===");
                return sb.ToString();
            }
        }
    }
}
