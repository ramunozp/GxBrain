using System;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Estado del modo solo lectura: lo pedido por el usuario (<see cref="Requested"/>) frente a lo que está
    /// vigente (<see cref="Applied"/>). Activar mientras hay una escritura o validación en curso no la corta:
    /// el modo toma efecto cuando esa operación termina (incluidos su deshacer y la limpieza de temporales).
    /// Desactivar es inmediato. Sin estado estático: cada coordinador tiene su instancia.
    /// </summary>
    public sealed class ReadOnlyModeSwitch
    {
        private readonly object _lock = new object();
        private bool _requested;
        private bool _applied;
        private bool _phaseNoticePending;

        public ReadOnlyModeSwitch(bool initial = false)
        {
            _requested = initial;
            _applied = initial;
        }

        /// <summary>Lo que pidió el usuario (se guarda en ajustes).</summary>
        public bool Requested { get { lock (_lock) return _requested; } }

        /// <summary>Lo que rige ahora mismo para las tools y el flujo de escritura.</summary>
        public bool Applied { get { lock (_lock) return _applied; } }

        /// <summary>Hay un cambio pedido que todavía no tomó efecto.</summary>
        public bool IsPending { get { lock (_lock) return _requested != _applied; } }

        /// <summary>
        /// Pide un valor. Devuelve true si ya rige; false si queda pendiente hasta que termine la operación en curso.
        /// </summary>
        /// <param name="readOnly">Valor pedido.</param>
        /// <param name="operationInProgress">Hay una escritura, validación o diff en curso.</param>
        /// <param name="phasesActive">Hay un plan de fases activo (para avisar una vez al siguiente validate/apply).</param>
        public bool Request(bool readOnly, bool operationInProgress, bool phasesActive = false)
        {
            lock (_lock)
            {
                _requested = readOnly;
                if (!readOnly)
                {
                    _applied = false;
                    _phaseNoticePending = false;
                    return true;
                }
                if (operationInProgress)
                    return false;
                _applied = true;
                if (phasesActive) _phaseNoticePending = true;
                return true;
            }
        }

        /// <summary>Llamar al terminar una operación. Aplica el cambio pendiente si ya no hay ninguna en curso.</summary>
        /// <returns>true si con esta llamada el modo solo lectura pasó a regir.</returns>
        public bool OnOperationEnded(bool operationInProgress, bool phasesActive = false)
        {
            lock (_lock)
            {
                if (operationInProgress || !_requested || _applied) return false;
                _applied = true;
                if (phasesActive) _phaseNoticePending = true;
                return true;
            }
        }

        /// <summary>Devuelve true una sola vez tras activarse con fases en curso; el siguiente validate/apply lo lleva.</summary>
        public bool TakePhaseNotice()
        {
            lock (_lock)
            {
                if (!_phaseNoticePending) return false;
                _phaseNoticePending = false;
                return true;
            }
        }
    }
}
