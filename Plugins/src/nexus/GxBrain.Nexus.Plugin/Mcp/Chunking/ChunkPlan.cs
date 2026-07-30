using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Mcp.Chunking
{
    // Bloque EXISTENTE del índice que el Paso 1 decidió que hay que modificar. Las líneas vienen tal
    // cual las devolvió el LLM sobre el índice que se le mandó — BlockAssembler es quien las corrige
    // por el lineShift acumulado antes de tocar el contenido real (CURRENT_TASK_SPEC.md §3.3).
    public sealed class ChunkTarget
    {
        [JsonProperty("startLine")]
        public int StartLine { get; set; }
        [JsonProperty("endLine")]
        public int EndLine { get; set; }
        [JsonProperty("reason")]
        public string Reason { get; set; }
    }

    // Punto de inserción para código NUEVO que no reemplaza ningún bloque existente (ej. agregar una
    // Sub nueva) — el Paso 1 no siempre es "reemplazar", parte es "insertar".
    public sealed class ChunkInsertion
    {
        [JsonProperty("afterLine")]
        public int AfterLine { get; set; }
        [JsonProperty("reason")]
        public string Reason { get; set; }
    }

    // Resultado del Paso 1 (Planificación de Inyección) — CURRENT_TASK_SPEC.md §3.2.
    public sealed class ChunkPlan
    {
        [JsonProperty("targets")]
        public List<ChunkTarget> Targets { get; set; } = new List<ChunkTarget>();

        [JsonProperty("newBlocksAfterLine")]
        public List<ChunkInsertion> NewBlocksAfterLine { get; set; } = new List<ChunkInsertion>();

        public bool IsEmpty =>
            (Targets == null || Targets.Count == 0) &&
            (NewBlocksAfterLine == null || NewBlocksAfterLine.Count == 0);

        // Uso real de esta llamada (Paso 1) — no viene del JSON del LLM, lo completa ChunkPlanner
        // tras parsear. Se acumula junto con el uso de cada llamada del Paso 2 para que
        // ChunkedWriteOrchestrator pueda reportar el costo/tokens REALES de toda la corrida (sin
        // esto, el chunking quedaría invisible para la barra de stats del usuario).
        [JsonIgnore]
        public int TokensIn { get; set; }
        [JsonIgnore]
        public int TokensOut { get; set; }
        [JsonIgnore]
        public decimal CostUsd { get; set; }
    }
}
