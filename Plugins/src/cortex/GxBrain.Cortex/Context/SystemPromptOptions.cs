using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>Opciones para armar la "ley compacta" del agente.</summary>
    public class SystemPromptOptions
    {
        public string Tone { get; set; } = "";
        /// <summary>Tools de lectura — derivadas del ToolRegistry (no hardcodeadas).</summary>
        public IReadOnlyList<string> ReadTools { get; set; } = new List<string>();
        /// <summary>Tools de escritura — derivadas del ToolRegistry (no hardcodeadas).</summary>
        public IReadOnlyList<string> WriteTools { get; set; } = new List<string>();
        /// <summary>
        /// true (Chat): la IA responde en JSON {explanation, actions[]} → GxBrain corre el pipeline.
        /// false (Terminal): la IA usa las tools nativas (opencode las ejecuta).
        /// </summary>
        public bool JsonActions { get; set; } = true;
        /// <summary>Número de herramientas de lectura disponibles.</summary>
        public int ReadToolCount { get; set; }
        /// <summary>Número de herramientas de escritura disponibles.</summary>
        public int WriteToolCount { get; set; }
        /// <summary>Número de mensaje en la sesión (1-based). Se usa para el recordatorio periódico cada 10.</summary>
        public int MessageCount { get; set; } = 0;
        /// <summary>Idioma de respuesta visible al usuario ("es" o "en"). Cualquier otro valor (incluido "auto") se trata como "es".</summary>
        public string Language { get; set; } = "es";
        /// <summary>
        /// true (cliente externo de terminal): el idioma lo marca la conversación del usuario, no <see cref="Language"/>.
        /// </summary>
        public bool FollowUserLanguage { get; set; }
        /// <summary>
        /// true: agente autónomo de KB (on_open/on_create/on_modify) — no pide aprobación,
        /// aplica directo. false (default): chat o terminal interactivo — pide aprobación.
        /// </summary>
        public bool IsAgent { get; set; }
        /// <summary>
        /// Línea de plataforma de la KB ("Plataforma de la KB: Web ... 'panel' = Web Panel"). Null o vacía: no se agrega.
        /// </summary>
        public string PlatformLine { get; set; }
    }
}
