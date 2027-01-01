using System.Threading;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Contador de escrituras en la KB (uno por coordinator). Sirve para saber si la KB cambió
    /// desde que se validó un plan.
    /// </summary>
    public sealed class KbWriteCounter
    {
        private long _count;

        public long Current => Interlocked.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }
}
