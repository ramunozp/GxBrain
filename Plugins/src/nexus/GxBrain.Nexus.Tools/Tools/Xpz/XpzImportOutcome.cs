namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    /// <summary>Interpreta el resultado de XpzServiceAccessor.Import (-1 = falló).</summary>
    public static class XpzImportOutcome
    {
        /// <summary>Mensaje de error si la importación falló, o null si terminó bien.</summary>
        public static string FailureMessage(int importedCount, string what) =>
            importedCount < 0
                ? $"GeneXus no pudo importar {what}: revisar el Output del IDE y el log de GxBrain."
                : null;
    }
}
