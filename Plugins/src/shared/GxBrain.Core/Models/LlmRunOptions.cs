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
            // Etiqueta corta y fija por LLAMADOR (ej. "chat", "phase", "phase-retry", "phase-decompose",
            // "turn-summary", "thinking-phrases", "sentinel-correct", "sentinel-learn", "d2-repair",
            // "docs") — pedido explícito del usuario (2026-07-19): sin esto, dos llamadas con distinto
            // propósito y distinto modelo quedaban indistinguibles en el log salvo por el SessionId (hay
            // que parsearlo a mano) o por proximidad de líneas (ambiguo con llamadas concurrentes —
            // causó un cruce real equivocado al analizar un timeout). Con Purpose, la línea de log de
            // Run()/timeout/error queda sola y autoexplicativa: quién la disparó, con qué modelo, y de
            // qué tamaño — sin tener que cruzar contra otras líneas del log.
            public string Purpose { get; set; }
            public string ContextFilePath { get; set; }  // fallback: archivo temporal (knowledge expansion)
            public string StaticContext { get; set; }    // tono + leyes + global skills + tools + formato (inyectar una vez por sesión)
            public string DynamicContext { get; set; }   // KB + tipo + objeto + historial (inyectar por prompt)
        }
    }
