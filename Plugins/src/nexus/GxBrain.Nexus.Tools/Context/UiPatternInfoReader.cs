using System.Threading;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>Envuelve un <see cref="IPatternInfoReader"/> y lo ejecuta en el hilo de UI (el SDK lo exige).</summary>
    public sealed class UiPatternInfoReader : IPatternInfoReader
    {
        private readonly IPatternInfoReader _inner;
        private readonly SynchronizationContext _ui;

        public UiPatternInfoReader(IPatternInfoReader inner, SynchronizationContext ui)
        {
            _inner = inner;
            _ui = ui;
        }

        public PatternInfo Read(string name, string type)
        {
            if (_ui == null) return _inner.Read(name, type);
            PatternInfo result = null;
            System.Exception error = null;
            _ui.Send(_ =>
            {
                try { result = _inner.Read(name, type); }
                catch (System.Exception ex) { error = ex; }
            }, null);
            if (error != null) throw error;   // ContextService lo captura y lo loguea como Warn
            return result;
        }
    }
}
