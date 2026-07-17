using Newtonsoft.Json;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Metadata de una sección del contexto (solo observabilidad/presupuesto, sin duplicar el texto:
    /// el contenido vive una sola vez en <see cref="ContextEnvelope.Markdown"/>).
    /// </summary>
    public sealed class ContextSection
    {
        [JsonProperty("name")]
        public string Name { get; }

        [JsonProperty("bytes")]
        public int Bytes { get; }

        [JsonProperty("present")]
        public bool Present { get; }

        public ContextSection(string name, int bytes, bool present)
        {
            Name = name;
            Bytes = bytes;
            Present = present;
        }
    }
}
