using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Resultado de <see cref="ContextService.BuildPromptContext"/> y carga que viaja entre módulos
    /// por el REST interno. Los módulos consumen el JSON (metadata); el LLM recibe <see cref="Markdown"/>.
    /// </summary>
    public sealed class ContextEnvelope
    {
        [JsonProperty("detectedObject")]
        public string DetectedObject { get; }

        [JsonProperty("totalBytes")]
        public int TotalBytes { get; }

        [JsonProperty("totalTokensEstim")]
        public int TotalTokensEstim { get; }

        [JsonProperty("sections")]
        public IReadOnlyList<ContextSection> Sections { get; }

        [JsonProperty("markdown")]
        public string Markdown { get; }

        // Subconjunto de Markdown que rara vez cambia entre turnos de la MISMA sesión (system prompt,
        // RAG/skill universal y del tipo detectado, manifest de la KB) — el consumidor (GxBrainCoordinator)
        // lo manda como StaticContext, que OpenCodeHttpClient inyecta una sola vez por combinación de
        // contenido (no en cada turno). No serializado — solo lo usa el proceso in-process que arma el
        // envelope, nunca viaja por el REST interno de get_context.
        [JsonIgnore]
        public string StableMarkdown { get; }

        // Subconjunto de Markdown que SÍ debe mandarse fresco en cada turno (contenido del objeto en
        // foco, RAG mencionado/de fase, SDT, errores aprendidos, historial) — va como DynamicContext.
        [JsonIgnore]
        public string FreshMarkdown { get; }

        public ContextEnvelope(string detectedObject, int totalBytes, int totalTokensEstim,
            IReadOnlyList<ContextSection> sections, string markdown,
            string stableMarkdown = null, string freshMarkdown = null)
        {
            DetectedObject = detectedObject;
            TotalBytes = totalBytes;
            TotalTokensEstim = totalTokensEstim;
            Sections = sections ?? new List<ContextSection>();
            Markdown = markdown ?? "";
            StableMarkdown = stableMarkdown ?? Markdown;
            FreshMarkdown = freshMarkdown ?? "";
        }

        /// <summary>Serializa el envelope al JSON que viaja por el REST interno.</summary>
        public string ToJson() => JsonConvert.SerializeObject(this, Formatting.Indented);
    }
}
