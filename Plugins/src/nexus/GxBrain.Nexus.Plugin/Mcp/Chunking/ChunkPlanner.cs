using System;
using GxBrain.Core.Models;
using GxBrain.Cortex.Chunking;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Runner;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Mcp.Chunking
{
    // Paso 1 del UniversalChunkingEngine (CURRENT_TASK_SPEC.md §3.2): llamada corta al LLM con el
    // ÍNDICE de bloques (nunca el contenido) para que devuelva qué bloques hay que tocar. Mismo
    // patrón de robustez que GxBrainCoordinator.DecomposeIntoPhases (sesión única por llamada,
    // timeout corto propio, 1 reintento ante respuesta vacía, extracción de JSON tolerante a texto
    // alrededor) — reutilizado a propósito, no reinventado.
    public static class ChunkPlanner
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(ChunkPlanner));

        // Paso 1 es solo clasificación de índice, nunca generación de código — no necesita el
        // timeout largo configurado para el chat real. Un valor bajo y fijo es suficiente y evita
        // que, si el proveedor tarda, el usuario espere tanto como esperaría por una generación de
        // código real (que sí lo justifica).
        private const int PlanTimeoutSeconds = 60;

        public static ChunkPlan Plan(OpenCodeHttpClient llmClient, string sessionIdBase, string model,
            string agentType, BlockIndex index, string userRequest)
        {
            if (llmClient == null) throw new ArgumentNullException(nameof(llmClient));
            if (index == null) throw new ArgumentNullException(nameof(index));

            var prompt =
                "Eres un planificador de ediciones de código GeneXus. Te doy el ÍNDICE de bloques de " +
                "un archivo (no el contenido) y el pedido del usuario. Elige qué bloques EXISTENTES " +
                "hay que modificar ('targets') y, si el pedido necesita código NUEVO que no reemplaza " +
                "ningún bloque existente, indica después de qué línea insertarlo ('newBlocksAfterLine'). " +
                "Un pedido puede necesitar VARIOS targets no contiguos — no elijas uno solo si el " +
                "pedido en verdad toca varios puntos del archivo.\n\n" +
                "IMPORTANTE: no expliques nada, no preguntes nada, no generes código todavía — solo " +
                "identificas DÓNDE hay que actuar. El código real se pide en un paso posterior.\n\n" +
                "Responde SOLO con un objeto JSON válido, sin texto adicional ni markdown:\n" +
                "{\"targets\":[{\"startLine\":N,\"endLine\":M,\"reason\":\"...\"}]," +
                "\"newBlocksAfterLine\":[{\"afterLine\":N,\"reason\":\"...\"}]}\n\n" +
                "Índice de bloques (formato 'i: Kind [Label] Lstart-Lend'):\n" +
                index.ToCompactListing() + "\n\n" +
                "Pedido del usuario:\n" + userRequest;

            var opts = new LlmRunOptions
            {
                // Única por llamada (Guid), mismo motivo que DecomposeIntoPhases: si esta llamada
                // hace timeout, una respuesta atrasada del servidor no se cuela en un turno futuro.
                SessionId = sessionIdBase + "::chunk-plan::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                AgentType = agentType,
                Model     = model,
                Purpose   = "chunk-plan",
                // Por-llamada (no mutando llmClient.TimeoutSeconds compartido — ver comentario en
                // LlmRunOptions.TimeoutSeconds): el campo compartido, mutado con try/finally, se
                // corrompía cuando otra tarea en paralelo (ej. un agente de fondo) leía el timeout
                // pisado mientras este seguía en vuelo.
                TimeoutSeconds = PlanTimeoutSeconds,
            };

            LlmResponse resp = null;
            string raw = "";
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                resp = llmClient.Run(opts, prompt);
                raw  = resp?.Explanation ?? "";
                if (!string.IsNullOrWhiteSpace(raw)) break;
                Log.Warn($"[ChunkPlanner] Intento {attempt}: respuesta vacía del modelo.");
            }

            var start = raw.IndexOf('{');
            var end   = raw.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                Log.Warn("[ChunkPlanner] El LLM no devolvió un objeto JSON válido en el Paso 1.");
                return null;
            }

            try
            {
                var json = raw.Substring(start, end - start + 1);
                var plan = JsonConvert.DeserializeObject<ChunkPlan>(json);
                if (plan == null || plan.IsEmpty)
                {
                    Log.Warn("[ChunkPlanner] El Paso 1 no devolvió ningún target ni inserción.");
                    return null;
                }
                plan.TokensIn  = resp?.TokensIn ?? 0;
                plan.TokensOut = resp?.TokensOut ?? 0;
                plan.CostUsd   = resp?.CostUsd ?? 0m;
                Log.Info($"[ChunkPlanner] Paso 1 OK: {plan.Targets?.Count ?? 0} target(s), {plan.NewBlocksAfterLine?.Count ?? 0} inserción(es).");
                return plan;
            }
            catch (Exception ex)
            {
                Log.Warn($"[ChunkPlanner] No se pudo parsear la respuesta del Paso 1: {ex.Message}");
                return null;
            }
        }
    }
}
