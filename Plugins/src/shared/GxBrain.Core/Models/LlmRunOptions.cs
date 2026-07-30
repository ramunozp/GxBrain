using System.Collections.Generic;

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
            // "docs", "context-classify") — pedido explícito del usuario (2026-07-19): sin esto, dos llamadas con distinto
            // propósito y distinto modelo quedaban indistinguibles en el log salvo por el SessionId (hay
            // que parsearlo a mano) o por proximidad de líneas (ambiguo con llamadas concurrentes —
            // causó un cruce real equivocado al analizar un timeout). Con Purpose, la línea de log de
            // Run()/timeout/error queda sola y autoexplicativa: quién la disparó, con qué modelo, y de
            // qué tamaño — sin tener que cruzar contra otras líneas del log.
            public string Purpose { get; set; }
            // Timeout de ESTA llamada puntual (segundos). Null = usa el timeout por defecto del cliente
            // (OpenCodeHttpClient.TimeoutSeconds). Por-llamada a propósito: antes varios llamadores
            // (context-classify, thinking-phrases, chat) mutaban el campo TimeoutSeconds del cliente
            // COMPARTIDO (guardar/restaurar con try/finally) — inofensivo en secuencial, pero los
            // agentes de fondo corren con Task.Run en paralelo al chat, así que una clasificación
            // rápida (timeout=30s) que arrancaba y terminaba en el medio de la corrida de un agente
            // le pisaba el timeout real (300s) por el de la clasificación, dejando al agente con solo
            // 30s por intento. Bug real, reproducido en vivo (2026-07-22, cruzado por timestamp exacto
            // en el log: la corrida de 'auditor-datos-sensibles' capturó timeout=30s de un
            // 'context-classify' concurrente que arrancó 150ms antes en otro hilo).
            public int? TimeoutSeconds { get; set; }
            public string ContextFilePath { get; set; }  // fallback: archivo temporal (knowledge expansion)
            public string StaticContext { get; set; }    // tono + leyes + global skills + tools + formato (inyectar una vez por sesión)
            public string DynamicContext { get; set; }   // KB + tipo + objeto + historial (inyectar por prompt)
            // Objeto(s) de KB que este agente va a tocar (ej: ["Transaction:TarjetaCliente"]).
            // Null o vacío = lock global (__global__) — no compite con agentes por objeto.
            // Con valores = lock por cada objeto listado, adquiridos en orden alfabético sin timeout.
            // El tiempo de espera en cola NO descuenta del timeout HTTP.
            public List<string> TargetObjects { get; set; }
            public int? AgentMcpPort { get; set; }
        }
    }
