namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>Reglas puras del modo solo lectura usadas por el coordinador (sin I/O, testables).</summary>
    public static class ReadOnlyGate
    {
        /// <summary>
        /// Tool suelta de escritura: con solo lectura se rechaza enseguida (no se acumula en el lote, que
        /// después se descartaba en silencio). null si se puede seguir.
        /// </summary>
        public static string LooseWriteRejection(bool readOnly, string lang, string tool)
            => readOnly ? ReadOnlyTexts.LooseToolRejected(lang, tool) : null;

        /// <summary>
        /// Alarma de rollback: solo si había operaciones que deshacer de esta corrida y no se deshizo ninguna.
        /// Una fase hecha a mano no tiene operaciones registradas y no debe disparar la alarma.
        /// </summary>
        public static bool RollbackAlertNeeded(int appliedPhases, int undoableEntries, int undone)
            => appliedPhases > 0 && undoableEntries > 0 && undone == 0;
    }
}
