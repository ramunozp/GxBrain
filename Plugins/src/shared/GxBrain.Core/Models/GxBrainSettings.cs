namespace GxBrain.Core.Models
{
    public class GxBrainSettings
    {
        public string Tone       { get; set; } = "default";
        public string ChatModel  { get; set; } = "";
        public string AgentModel { get; set; } = "";
        public bool   ReadOnly           { get; set; } = true;
#if DEBUG
        public bool   EnableLogging      { get; set; } = true;
#else
        public bool   EnableLogging      { get; set; } = false;
#endif
        public string Language           { get; set; } = "es";
        public bool   IsPanelOpen        { get; set; } = false;
        public int    KnowledgeTtlHours  { get; set; } = 1;
        public int    ChatTimeoutSeconds { get; set; } = 300;   // max espera de respuesta del LLM

        public int    PanelWidth    { get; set; }
        public int    PanelHeight   { get; set; }
        public string DockLocation  { get; set; }
        public bool   IsPinned      { get; set; } = true;

        // Nombres de objetos (separados por coma) que el reporte FUNCIONAL excluye siempre,
        // además de GAM/Control/Logs_Save/Logs_Session (hardcodeados en DocumentationPipeline).
        // Se parsea con .Split(',') donde se usa — acá queda tal cual la tipeó el usuario.
        public string DocsExcludedObjects { get; set; } = "";
    }
}
