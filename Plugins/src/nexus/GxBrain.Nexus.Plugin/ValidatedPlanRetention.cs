namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Decide si apply_plan debe descartar el planId validado. Un rechazo anterior a escribir nada (solo
    /// lectura, diff rechazado, otra escritura en curso, ...) lo conserva: se puede reintentar con el mismo
    /// planId, sujeto a la vigencia de <see cref="ValidatedPlanFreshness"/>.
    /// </summary>
    public static class ValidatedPlanRetention
    {
        public static bool ShouldDiscard(long writesBefore, long writesAfter, bool success, bool applied)
            => writesAfter != writesBefore || (success && applied);
    }
}
