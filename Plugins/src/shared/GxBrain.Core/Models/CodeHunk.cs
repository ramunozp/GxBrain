namespace GxBrain.Core.Models
{
    // Un cambio puntual anclado a texto EXACTO que ya existe en una part (Source/Rules/Events).
    // Ver CodeHunkApplier: nunca reescribe el resto del archivo, solo actúa alrededor del ancla.
    public enum HunkOperation
    {
        Unknown,
        InsertAfter,  // agrega Content comentado, inmediatamente después de Anchor
        InsertBefore, // agrega Content comentado, inmediatamente antes de Anchor
        Replace,      // Anchor queda activo sin tocar; Content se agrega comentado como propuesta de reemplazo
        Delete        // Anchor queda activo sin tocar; se agrega una nota comentada sugiriendo eliminarlo
    }

    public class CodeHunk
    {
        public HunkOperation Op { get; set; }

        // Texto EXACTO (una o más líneas, separadas por '\n') que ya existe en el contenido actual
        // de la part. Es la única forma de ubicar dónde actúa este hunk — si no matchea tal cual,
        // el hunk se rechaza (nunca se inserta a ciegas).
        public string Anchor { get; set; }

        // Código nuevo a proponer (insert_after/insert_before/replace). Vacío/null en delete.
        public string Content { get; set; }

        public static HunkOperation ParseOp(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "insert_after":  return HunkOperation.InsertAfter;
                case "insert_before": return HunkOperation.InsertBefore;
                case "replace":       return HunkOperation.Replace;
                case "delete":        return HunkOperation.Delete;
                default:              return HunkOperation.Unknown;
            }
        }
    }
}
