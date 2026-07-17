using System.Collections.Generic;
using System.Threading;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Envuelve al <see cref="KbReader"/> y ejecuta la lectura en el hilo de UI. El SDK de GeneXus
    /// requiere acceder al modelo de la KB desde el hilo de UI; si se llama desde un hilo de fondo,
    /// puede fallar o colgar. Si no hay contexto de UI, lee directo.
    ///
    /// La lectura NO se manda en un único Send: eso dejaba al hilo de UI ocupado durante todo el
    /// recorrido de la KB (referencias incluidas) y congelaba el IDE mientras se generaba el
    /// contexto. En su lugar, se pasa un marshaller al KbReader para que reparta el trabajo en
    /// lotes cortos, dejando que la UI despache mensajes entre lote y lote.
    /// </summary>
    public sealed class UiKbReader : IKbReader
    {
        private readonly KbReader _inner;
        private readonly SynchronizationContext _ui;

        public UiKbReader(KbReader inner, SynchronizationContext ui)
        {
            _inner = inner;
            _ui = ui;
        }

        public IReadOnlyList<KbObjectInfo> ReadAll()
        {
            if (_ui == null) return _inner.ReadAll();
            return _inner.ReadAll(work => _ui.Send(_ => work(), null));
        }
    }
}
