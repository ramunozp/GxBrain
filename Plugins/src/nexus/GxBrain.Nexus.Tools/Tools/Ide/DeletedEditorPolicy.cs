namespace GxBrain.Nexus.Tools.Tools.Ide
{
    /// <summary>Regla pura: decide si la pestaña de un documento abierto corresponde a un objeto borrado.</summary>
    public static class DeletedEditorPolicy
    {
        /// <param name="isNew">Objeto nuevo que todavía no se ha guardado (no está en la KB, pero no fue borrado).</param>
        /// <param name="isInMemory">Documento en memoria (no persiste en la KB).</param>
        /// <param name="markedDeleted">El propio objeto del editor quedó marcado como borrado.</param>
        /// <param name="existsInKb">La KB todavía devuelve el objeto por su clave.</param>
        public static bool IsStale(bool isNew, bool isInMemory, bool markedDeleted, bool existsInKb)
        {
            if (isNew || isInMemory) return false;
            return markedDeleted || !existsInKb;
        }
    }
}
