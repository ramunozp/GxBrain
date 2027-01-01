using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Proceso candidato a ser GeneXus. Path null: no se pudo leer su ejecutable.</summary>
    public sealed class ProcessEntry
    {
        public int Id { get; set; }
        public string Path { get; set; }
    }

    /// <summary>Espera a que el usuario cierre GeneXus. Nunca cierra procesos.</summary>
    public sealed class GeneXusWaiter
    {
        private readonly Func<IEnumerable<ProcessEntry>> _processes;
        private readonly Func<DateTime> _now;
        private readonly Action<TimeSpan> _sleep;

        public GeneXusWaiter(Func<IEnumerable<ProcessEntry>> processes, Func<DateTime> now, Action<TimeSpan> sleep)
        {
            _processes = processes;
            _now = now;
            _sleep = sleep;
        }

        public bool IsOpen(string genexusExe)
        {
            var expected = Path.GetFullPath(genexusExe);
            return _processes().Any(p => p.Path == null
                || string.Equals(Path.GetFullPath(p.Path), expected, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>true cuando GeneXus queda cerrado; false si se agota el límite.</summary>
        public bool WaitUntilClosed(string genexusExe, TimeSpan limit, Action onWaiting)
        {
            var deadline = _now() + limit;
            bool announced = false;
            while (IsOpen(genexusExe))
            {
                if (_now() >= deadline) return false;
                if (!announced) { onWaiting?.Invoke(); announced = true; }
                _sleep(TimeSpan.FromSeconds(2));
            }
            return true;
        }
    }
}
