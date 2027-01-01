using System;
using System.Diagnostics;
using System.Threading;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Una petición de confirmación con vencimiento. Es el único lugar que decide si una respuesta llegó a tiempo:
    /// la dada a tiempo nunca se pierde y la tardía nunca se aplica. Sin WinForms, para poder probarla.
    /// </summary>
    public sealed class ReadOnlyConfirmation
    {
        private readonly object _gate = new object();
        private readonly TimeSpan _timeout;
        private readonly Func<TimeSpan> _elapsed;
        private readonly ManualResetEventSlim _closed = new ManualResetEventSlim(false);
        private bool? _answer;

        /// <param name="timeout">Plazo para responder.</param>
        /// <param name="elapsed">Tiempo transcurrido desde la petición; null = reloj real.</param>
        public ReadOnlyConfirmation(TimeSpan timeout, Func<TimeSpan> elapsed = null)
        {
            _timeout = timeout;
            if (elapsed == null)
            {
                var clock = Stopwatch.StartNew();
                elapsed = () => clock.Elapsed;
            }
            _elapsed = elapsed;
        }

        /// <summary>Tiempo que queda para responder; cero si ya se cerró o venció.</summary>
        public TimeSpan Remaining
        {
            get
            {
                if (_closed.IsSet) return TimeSpan.Zero;
                var left = _timeout - _elapsed();
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }

        /// <summary>Registra la respuesta. false si ya estaba cerrada o el plazo venció: no se aplica.</summary>
        public bool TryAnswer(bool yes)
        {
            lock (_gate)
            {
                if (_closed.IsSet) return false;
                bool inTime = _elapsed() < _timeout;
                if (inTime) _answer = yes;
                _closed.Set();
                return inTime;
            }
        }

        /// <summary>Cierra sin respuesta (no se pudo mostrar el diálogo).</summary>
        public void Abandon()
        {
            lock (_gate) _closed.Set();
        }

        /// <summary>Espera hasta la respuesta o el vencimiento. true = sí, false = no, null = sin respuesta.</summary>
        public bool? Wait()
        {
            while (!_closed.IsSet)
            {
                var left = Remaining;
                if (left == TimeSpan.Zero) break;
                _closed.Wait(left);
            }
            lock (_gate)
            {
                _closed.Set();   // a partir de aquí ninguna respuesta se acepta
                return _answer;
            }
        }
    }

    /// <summary>Deja una sola confirmación pendiente a la vez.</summary>
    public sealed class ReadOnlyConfirmationSlot
    {
        private ReadOnlyConfirmation _current;

        /// <summary>false si ya hay una confirmación pendiente.</summary>
        public bool TryOpen(ReadOnlyConfirmation confirmation)
            => Interlocked.CompareExchange(ref _current, confirmation, null) == null;

        public void Release(ReadOnlyConfirmation confirmation)
            => Interlocked.CompareExchange(ref _current, null, confirmation);
    }
}
