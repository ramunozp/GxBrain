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
        // todavía, así que no hay forma de inferir su tipo salvo que el LLM lo declare aquí — sin esto,
        // ContextService no puede cargar el RAG del tipo correcto (ej. WebPanel) antes de crearlo.
        [JsonProperty("objectTypes")]
        public Dictionary<string, string> ObjectTypes { get; set; } = new Dictionary<string, string>();
        [JsonProperty("scope")]
        public string Scope      { get; set; }

        // Fragmento VERBATIM (no resumido/parafraseado) del pedido original del usuario que corresponde
        // a los objetos de ESTA fase — ej. la lista literal de campos/atributos que el usuario escribió
        // para este objeto puntual. Bug real (2026-07-23, TarjetaCliente/AuditoriaSeguridad): cuando el
        // plan se arma vía DecomposeIntoPhases (descomposición interna del chat, ANTES de tener acciones
        // concretas), 'description'/'scope' solían resumirse a un título genérico ("con los campos
        // solicitados"), y la fase siguiente — que corre en sesión aislada, sin el pedido original — no
        // tenía forma de saber cuáles eran esos campos. Separado de 'description' (etiqueta corta para
        // la UI) para no obligar a que esta sea larga ni technical-jargon-free.
        [JsonProperty("requestedDetails", NullValueHandling = NullValueHandling.Ignore)]
        public string RequestedDetails { get; set; }

        // Lotes de líneas de UNA part de UN objeto (siempre el único nombre en ObjectNames) que esta
        // fase debe cubrir — usado solo por el "peor caso" del UniversalChunkingEngine (reescritura/
        // comentado total de un archivo grande, ver CURRENT_TASK_SPEC.md §3.4). Null/vacío en toda
        // fase "normal" multi-objeto — no rompe el uso existente, que nunca lo setea.
        [JsonProperty("blockRanges", NullValueHandling = NullValueHandling.Ignore)]
        public List<BlockRange> BlockRanges { get; set; }

        // Nombre de la part que ChunkedWriteOrchestrator está reescribiendo en esta corrida de fases
        // (SourcePart/RulesPart/EventsPart) — necesario para que ExecuteNextPhase sepa con qué tool
        // de lectura reconstruir el contenido vigente antes de armar el Shadow Context de esta fase.
        [JsonProperty("partName", NullValueHandling = NullValueHandling.Ignore)]
        public string PartName { get; set; }

        [JsonProperty("tasks", NullValueHandling = NullValueHandling.Ignore)]
        public List<PhaseTaskDefinition> Tasks { get; set; }
    }

    public class PhaseTaskDefinition
    {
        [JsonProperty("number")]
        public int Number { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("action")]
        public string Action { get; set; }

        [JsonProperty("objectName")]
        public string ObjectName { get; set; }

        [JsonProperty("objectType")]
        public string ObjectType { get; set; }
    }

    // Rango de líneas 1-based inclusive, ya corregido por el lineShift acumulado de fases previas de
    // la MISMA corrida (ver BlockAssembler.ApplyShift) — nunca el rango crudo del índice original.
    public sealed class BlockRange
    {
        [JsonProperty("startLine")]
        public int StartLine { get; set; }
        [JsonProperty("endLine")]
        public int EndLine { get; set; }
    }
}
