namespace GxBrain.Core.Models
{
    public class GxBrainSettings
    {
        public string Tone       { get; set; } = "default";
        public string ChatModel  { get; set; } = "";
        public string AgentModel { get; set; } = "";
        // Nivel de razonamiento del agente "build" (el que redacta código GeneXus real y responde
        // el chat) — "none"|"low"|"medium"|"high". Default "medium": techo intermedio entre dejarlo
        // sin límite (variable, 43 a 10.280 tokens de razonamiento visto en log real) y apagarlo del
        // todo (riesgo de respuestas vacías, visto con phase-decompose en "none").
        public string ReasoningEffort { get; set; } = "medium";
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
        // Se parsea con .Split(',') donde se usa — aquí queda tal cual la tipeó el usuario.
        public string DocsExcludedObjects { get; set; } = "";

        // Última cantidad de videos contada en la sección "## Videos" del README de GitHub.
        // null = todavía no se chequeó nunca (primer chequeo solo establece la línea base, sin
        // avisar) — no confundir con 0 (chequeado, cero videos encontrados).
        public int? VideoCount { get; set; }

        // Última versión de release de GitHub notificada al usuario (tag_name sin prefijo 'v').
        // null = nunca se notificó. Se persiste en BD para evitar avisos repetidos cada arranque.
        public string LastNotifiedVersion { get; set; }
    }
}
