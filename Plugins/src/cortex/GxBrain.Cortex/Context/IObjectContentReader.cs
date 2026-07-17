namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Lee los datos reales del objeto en foco (estructura + parts) desde la KB. Devuelve null si el
    /// objeto no existe o el tipo no aporta contenido. La implementación vive en nexus (toca el SDK).
    /// </summary>
    public interface IObjectContentReader
    {
        FocusObjectContent Read(string name, string type);

        /// <summary>Estructura real de un SDT (items: nombre, tipo, colección) formateada, o null si no existe.</summary>
        string ReadSdtStructure(string name);
    }
}
