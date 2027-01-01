using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Tiempos por objeto de las fases de un guardado del SDK (antes, grabando, después). Cada objeto lleva
    /// su propio reloj, así los guardados anidados (una Table dentro de su Transaction) se miden aparte.
    /// Con el log apagado no hace nada.
    /// </summary>
    public sealed class SaveTimingRecorder
    {
        private sealed class Timing
        {
            public readonly Stopwatch Total = Stopwatch.StartNew();
            public long Mark;
        }

        private readonly Func<bool> _enabled;
        private readonly Action<string> _write;
        // Referencia débil: un guardado que falla (sin "después") no retiene el objeto.
        private readonly ConditionalWeakTable<object, Timing> _running = new ConditionalWeakTable<object, Timing>();
        private readonly object _gate = new object();

        public SaveTimingRecorder(Func<bool> enabled, Action<string> write)
        {
            _enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
            _write = write ?? throw new ArgumentNullException(nameof(write));
        }

        public bool Enabled => _enabled();

        public void Before(object key, Func<string> describe)
        {
            if (!Enabled) return;
            lock (_gate)
            {
                _running.Remove(key);
                _running.Add(key, new Timing());
            }
        }

        // "antes-de-saving": del inicio del guardado hasta que se graba el contenido.
        public void Saving(object key, Func<string> describe)
        {
            if (!Enabled || !_running.TryGetValue(key, out var timing)) return;
            timing.Mark = timing.Total.ElapsedMilliseconds;
            Write(describe, "antes-de-saving", timing.Mark);
        }

        // "desde-saving": desde ahí hasta el commit; "total": el guardado completo.
        public void After(object key, Func<string> describe)
        {
            if (!Enabled) return;
            Timing timing;
            lock (_gate)
            {
                if (!_running.TryGetValue(key, out timing)) return;
                _running.Remove(key);
            }
            var total = timing.Total.ElapsedMilliseconds;
            Write(describe, "desde-saving", total - timing.Mark);
            Write(describe, "total", total);
        }

        private void Write(Func<string> describe, string phase, long ms)
            => _write($"[Perf] sdk-save obj={describe()} fase={phase} ms={ms}");
    }
}
