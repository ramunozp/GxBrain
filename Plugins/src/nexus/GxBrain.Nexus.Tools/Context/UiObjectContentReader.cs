using System.Threading;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Envuelve un <see cref="IObjectContentReader"/> y ejecuta la lectura en el hilo de UI. El SDK de
    /// GeneXus exige acceder al modelo desde el hilo de UI. Si no hay contexto de UI, lee directo.
    /// </summary>
    public sealed class UiObjectContentReader : IObjectContentReader
    {
        private readonly IObjectContentReader _inner;
        private readonly SynchronizationContext _ui;

        public UiObjectContentReader(IObjectContentReader inner, SynchronizationContext ui)
        {
            _inner = inner;
            _ui = ui;
        }

        public FocusObjectContent Read(string name, string type)
        {
            if (_ui == null) return _inner.Read(name, type);
            FocusObjectContent result = null;
            _ui.Send(_ => result = _inner.Read(name, type), null);
            return result;
        }

        public string ReadSdtStructure(string name)
        {
            if (_ui == null) return _inner.ReadSdtStructure(name);
            string result = null;
            _ui.Send(_ => result = _inner.ReadSdtStructure(name), null);
            return result;
        }
    }
}
