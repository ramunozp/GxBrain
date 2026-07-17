using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    public class PhaseDefinition
    {
        // Nombres en minúscula explícitos: el panel (IeChatHtmlBuilder.cs) lee p.number/p.description
        // en JS, y JsonConvert.SerializeObject sin esto emite PascalCase (Number/Description),
        // que en JS da undefined.
        [JsonProperty("number")]
        public int    Number      { get; set; }
        [JsonProperty("description")]
        public string Description { get; set; }
        [JsonProperty("objectNames")]
        public List<string> ObjectNames { get; set; } = new List<string>();
        // Tipo GeneXus (Transaction/WebPanel/Panel/Procedure/SDT/Table) por nombre de ObjectNames.
        // Necesario para objetos NUEVOS que la fase va a crear: no están en el inventario de la KB
        // todavía, así que no hay forma de inferir su tipo salvo que el LLM lo declare acá — sin esto,
        // ContextService no puede cargar el RAG del tipo correcto (ej. WebPanel) antes de crearlo.
        [JsonProperty("objectTypes")]
        public Dictionary<string, string> ObjectTypes { get; set; } = new Dictionary<string, string>();
        [JsonProperty("scope")]
        public string Scope      { get; set; }
    }
}
