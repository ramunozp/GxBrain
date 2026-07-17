namespace GxBrain.Cortex.Context
{
    /// <summary>Evento de progreso de la generación del contexto (lo muestra el chat: welcome + 1er mensaje).</summary>
    public class ContextProgressEvent
    {
        public string Phase { get; }
        public string Detail { get; }
        public bool Done { get; }

        public ContextProgressEvent(string phase, string detail, bool done)
        {
            Phase = phase;
            Detail = detail;
            Done = done;
        }
    }
}
