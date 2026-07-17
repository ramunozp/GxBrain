namespace GxBrain.Core.Interfaces
{
    /// <summary>
    /// Da a Sentinel un vistazo acotado del objeto en foco (no toda la KB): sus relaciones de
    /// primer nivel, para que la corrección no choque con objetos ya existentes.
    /// </summary>
    public interface IKbMemoryAccessor
    {
        /// <summary>
        /// Texto compacto con el objeto en foco y sus relaciones de 1er nivel, o null si no hay
        /// datos disponibles (objeto no encontrado, contexto todavía no armado, etc.).
        /// </summary>
        string GetFocusContext(string objectName);
    }
}
