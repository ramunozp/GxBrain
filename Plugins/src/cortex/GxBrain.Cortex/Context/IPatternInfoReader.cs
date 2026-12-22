namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Lee de la KB si el objeto en foco es generado por un patrón o es padre de una instancia.
    /// Contrato en cortex; la implementación vive en nexus (toca el SDK de patrones). Devuelve null si el
    /// objeto no tiene relación con un patrón. Puede lanzar: el llamador (ContextService) lo captura.
    /// </summary>
    public interface IPatternInfoReader
    {
        PatternInfo Read(string name, string type);
    }
}
