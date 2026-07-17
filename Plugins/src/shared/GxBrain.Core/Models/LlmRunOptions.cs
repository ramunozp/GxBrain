namespace GxBrain.Core.Models
    {
        public class LlmRunOptions
        {
            public string SessionId { get; set; }
            // Clave alternativa para cancelación (botón "Detener"). Cuando un Run() usa un SessionId
            // único (ej. sesión opencode descartable para no ensuciar el historial del chat), este
            // campo permite igual que stopPrompt lo encuentre bajo la sesión GxBrain "real" del
            // usuario. Si no se especifica, se cancela bajo SessionId como siempre.
            public string CancelGroupId { get; set; }
            public string AgentType { get; set; }        // e.g. "transaction-agent", "webpanel-agent"
            public string Model { get; set; }             // formato: "provider/model-id" (ej: "opencode/gpt-5-mini")
            public string ContextFilePath { get; set; }  // fallback: archivo temporal (knowledge expansion)
            public string StaticContext { get; set; }    // tono + leyes + global skills + tools + formato (inyectar una vez por sesión)
            public string DynamicContext { get; set; }   // KB + tipo + objeto + historial (inyectar por prompt)
        }
    }
