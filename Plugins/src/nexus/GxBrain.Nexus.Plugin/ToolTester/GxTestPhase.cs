namespace GxBrain.Nexus.Plugin.ToolTester
{
    public enum GxTestPhase
    {
        Create,
        Read,
        Modify,
        Summary,
        Complex
    }

    public static class GxTestPhaseExtensions
    {
        public static string ToDisplayString(this GxTestPhase phase)
        {
            switch (phase)
            {
                case GxTestPhase.Create: return "CREATE (Fase 1 - Crear objetos de prueba)";
                case GxTestPhase.Read: return "READ (Fase 2 - Verificar objetos creados)";
                case GxTestPhase.Modify: return "MODIFY (Fase 3 - Modificar objetos creados)";
                case GxTestPhase.Summary: return "SUMMARY (Fase 4 - Generar reporte)";
                case GxTestPhase.Complex: return "COMPLEX (Escenarios multi-objeto complejos)";
                default: return phase.ToString();
            }
        }

        public static string ToLogPrefix(this GxTestPhase phase)
        {
            switch (phase)
            {
                case GxTestPhase.Create: return "[CREATE]";
                case GxTestPhase.Read: return "[READ]";
                case GxTestPhase.Modify: return "[MODIFY]";
                case GxTestPhase.Summary: return "[SUMMARY]";
                case GxTestPhase.Complex: return "[COMPLEX]";
                default: return "[" + phase.ToString().ToUpper() + "]";
            }
        }
    }
}