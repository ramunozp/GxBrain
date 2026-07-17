namespace GxBrain.Cortex.Context
{
    /// <summary>Receptor de eventos de progreso. La UI (Panel/Coordinator) implementa esto para mostrarlos.</summary>
    public interface IContextProgress
    {
        void Report(ContextProgressEvent ev);
    }
}
