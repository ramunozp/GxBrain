using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Cortex.Chunking;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Runner;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Plugin.Mcp.Chunking
{
    public sealed class ChunkedWriteResult
    {
        public string Content { get; set; }
        public int BlocksTouched { get; set; }

        // Uso REAL acumulado de todas las llamadas al LLM de esta corrida (Paso 1 + un Paso 2 por
        // bloque) — sin esto, el costo/tokens de una escritura chunkeada quedaría invisible para la
        // barra de stats del usuario (solo se vería lo del turno "envolvente", que no llama al LLM
        // directamente en este camino).
        public int TokensIn { get; set; }
        public int TokensOut { get; set; }
        public decimal CostUsd { get; set; }
    }

    // Resultado del Paso 2 para UN bloque — el texto generado más el uso real de esa llamada.
    internal sealed class BlockGenerationResult
    {
        public string Content { get; set; }
        public int TokensIn { get; set; }
        public int TokensOut { get; set; }
        public decimal CostUsd { get; set; }
    }

    // Orquesta el UniversalChunkingEngine completo para UNA part de UN objeto (CURRENT_TASK_SPEC.md
    // §3): Paso 1 (ChunkPlanner) → Paso 2 por bloque (Shadow Context, esta clase) → Motor de Costura
    // (BlockAssembler). Devuelve el contenido final completo, listo para viajar como 'content' de un
    // set_part_content normal — el llamador (GxBrainCoordinator) es quien lo somete a
    // ValidateAndCorrect/DryRun/Sentinel/diff, exactamente igual que cualquier otro plan.
    //
    // Puro respecto de la KB real: solo lee (vía IGxToolsWrapper, tools de lectura ya existentes) y
    // llama al LLM — nunca escribe. Best-effort en cada paso: si algo falla, devuelve null y quien
    // llama decide el fallback (hoy: seguir con el flujo normal, con el riesgo de timeout ya conocido
    // y documentado — no es peor que el comportamiento actual).
    public static class ChunkedWriteOrchestrator
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(ChunkedWriteOrchestrator));

        // Presupuesto de caracteres por lado (antes/después del bloque) para el Shadow Context del
        // Paso 2 — evita repetir la causa 2 del log real (CURRENT_TASK_SPEC.md §0): mandar demasiado
        // contexto de lectura en una sola llamada.
        private const int AntecedentesMaxCharsPerSide = 2500;
        private const int GenerateTimeoutSeconds = 180;

        public static ChunkedWriteResult TryBuildMergedContent(
            OpenCodeHttpClient llmClient, IGxToolsWrapper tools, SessionContext session,
            string sessionIdBase, string model, string agentType,
            string objectName, string objectType, string partName, string userRequest,
            int thresholdChars)
        {
            if (llmClient == null || tools == null) return null;

            var current = ReadPartContent(tools, session, objectName, objectType, partName);
            if (current.Length <= thresholdChars)
            {
                Log.Info($"[ChunkedWriteOrchestrator] '{objectType}:{objectName}/{partName}' ({current.Length} chars) no supera el umbral ({thresholdChars}) — no amerita chunking.");
                return null;
            }

            var partKind = ToPartKind(partName);
            if (partKind == null)
            {
                Log.Warn($"[ChunkedWriteOrchestrator] Part '{partName}' no soportada por el chunking — se deja el flujo normal.");
                return null;
            }

            var index = BlockStructureMapper.Map(current, partKind.Value);
            Log.Info($"[ChunkedWriteOrchestrator] Índice de '{objectType}:{objectName}/{partName}': {index.Blocks.Count} bloque(s) sobre {index.TotalLines} línea(s).");

            var plan = ChunkPlanner.Plan(llmClient, sessionIdBase, model, agentType, index, userRequest);
            if (plan == null)
            {
                Log.Warn("[ChunkedWriteOrchestrator] Paso 1 no devolvió un plan utilizable.");
                return null;
            }

            var edits = new List<BlockEdit>();
            var lines = GxLineText.SplitLines(current);
            int tokensIn = plan.TokensIn, tokensOut = plan.TokensOut;
            decimal costUsd = plan.CostUsd;

            foreach (var target in plan.Targets ?? new List<ChunkTarget>())
            {
                var gen = GenerateBlock(llmClient, sessionIdBase, model, agentType, lines,
                    target.StartLine, target.EndLine, target.Reason, userRequest);
                if (gen == null)
                {
                    Log.Warn($"[ChunkedWriteOrchestrator] Paso 2 falló para el target L{target.StartLine}-L{target.EndLine} — se omite (best-effort, el resto de los bloques igual se aplica).");
                    continue;
                }
                tokensIn += gen.TokensIn; tokensOut += gen.TokensOut; costUsd += gen.CostUsd;
                edits.Add(BlockEdit.Replace(target, gen.Content));
            }

            foreach (var insertion in plan.NewBlocksAfterLine ?? new List<ChunkInsertion>())
            {
                var gen = GenerateBlock(llmClient, sessionIdBase, model, agentType, lines,
                    insertion.AfterLine + 1, insertion.AfterLine, insertion.Reason, userRequest);
                if (gen == null)
                {
                    Log.Warn($"[ChunkedWriteOrchestrator] Paso 2 falló para la inserción tras L{insertion.AfterLine} — se omite.");
                    continue;
                }
                tokensIn += gen.TokensIn; tokensOut += gen.TokensOut; costUsd += gen.CostUsd;
                edits.Add(BlockEdit.Insert(insertion, gen.Content));
            }

            if (edits.Count == 0)
            {
                Log.Warn("[ChunkedWriteOrchestrator] Ningún bloque se generó con éxito — no hay nada para costurar.");
                return null;
            }

            var merged = BlockAssembler.Apply(current, edits);
            Log.Info($"[ChunkedWriteOrchestrator] Costura OK: {edits.Count} bloque(s) aplicado(s), contenido final {merged.Length} chars (original {current.Length}).");
            return new ChunkedWriteResult
            {
                Content = merged, BlocksTouched = edits.Count,
                TokensIn = tokensIn, TokensOut = tokensOut, CostUsd = costUsd
            };
        }

        // Paso 2 (CURRENT_TASK_SPEC.md §3): Shadow Context — antecedentes de solo lectura (recortados
        // a un presupuesto por lado) + el bloque a modificar (vacío si es una inserción pura), exige
        // que el LLM devuelva ÚNICAMENTE el bloque nuevo envuelto en una etiqueta estructurada.
        private static BlockGenerationResult GenerateBlock(OpenCodeHttpClient llmClient, string sessionIdBase, string model,
            string agentType, string[] lines, int startLine, int endLine, string reason, string userRequest)
        {
            var isInsertion = endLine < startLine;
            var before = ExtractAntecedent(lines, Math.Max(1, startLine - 200), startLine - 1, fromEnd: true);
            var after  = ExtractAntecedent(lines, endLine + 1, Math.Min(lines.Length, endLine + 200), fromEnd: false);
            var blockText = isInsertion ? "(no aplica — es una inserción de código nuevo, no hay bloque previo)"
                : string.Join("\n", lines.Skip(startLine - 1).Take(endLine - startLine + 1));

            var prompt =
                "Eres un generador de código GeneXus acotado a UN bloque puntual de un archivo mucho más " +
                "grande. NO ves el archivo completo — solo el fragmento de abajo. Tu única tarea es " +
                "devolver el código NUEVO de ese bloque puntual.\n\n" +
                "Pedido original del usuario:\n" + userRequest + "\n\n" +
                "Motivo de este bloque (según el planificador): " + (reason ?? "(sin especificar)") + "\n\n" +
                "[ANTECEDENTES_SOLO_LECTURA — líneas ANTERIORES, NUNCA las repitas en tu respuesta]\n" +
                before + "\n\n" +
                (isInsertion
                    ? "[PUNTO_DE_INSERCIÓN — el código que generes se va a insertar DESPUÉS de los antecedentes de arriba y ANTES de los siguientes]\n"
                    : "[BLOQUE_A_MODIFICAR — reemplázalo entero por tu versión nueva]\n" + blockText + "\n\n") +
                "[ANTECEDENTES_SOLO_LECTURA — líneas SIGUIENTES, NUNCA las repitas en tu respuesta]\n" +
                after + "\n\n" +
                "IMPORTANTE: los antecedentes son SOLO para que entiendas variables globales, ciclos " +
                "abiertos o contexto circundante — NUNCA los repitas ni los modifiques en tu respuesta. " +
                "Devuelve ÚNICAMENTE el código nuevo de " + (isInsertion ? "la inserción" : "el bloque") +
                ", envuelto EXACTAMENTE así, sin texto antes ni después:\n" +
                "<<<BLOQUE_NUEVO>>>\n(tu código aquí)\n<<<FIN_BLOQUE_NUEVO>>>";

            var opts = new LlmRunOptions
            {
                SessionId = sessionIdBase + "::chunk-generate::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                AgentType = agentType,
                Model     = model,
                Purpose   = "chunk-generate",
                // Por-llamada (no mutando llmClient.TimeoutSeconds compartido — ver comentario en
                // LlmRunOptions.TimeoutSeconds).
                TimeoutSeconds = GenerateTimeoutSeconds,
            };

            try
            {
                var resp = llmClient.Run(opts, prompt);
                var raw  = resp?.Explanation ?? "";

                const string openTag  = "<<<BLOQUE_NUEVO>>>";
                const string closeTag = "<<<FIN_BLOQUE_NUEVO>>>";
                var openIdx  = raw.IndexOf(openTag, StringComparison.Ordinal);
                var closeIdx = raw.IndexOf(closeTag, StringComparison.Ordinal);
                if (openIdx < 0 || closeIdx <= openIdx)
                {
                    Log.Warn($"[ChunkedWriteOrchestrator] Paso 2 (L{startLine}-L{endLine}): el LLM no devolvió las etiquetas esperadas.");
                    return null;
                }
                var content = raw.Substring(openIdx + openTag.Length, closeIdx - (openIdx + openTag.Length)).Trim('\n', '\r');
                return new BlockGenerationResult
                {
                    Content = content,
                    TokensIn = resp?.TokensIn ?? 0,
                    TokensOut = resp?.TokensOut ?? 0,
                    CostUsd = resp?.CostUsd ?? 0m
                };
            }
            catch (Exception ex)
            {
                Log.Warn($"[ChunkedWriteOrchestrator] Paso 2 (L{startLine}-L{endLine}) falló: {ex.Message}");
                return null;
            }
        }

        private static string ExtractAntecedent(string[] lines, int fromLine, int toLine, bool fromEnd)
        {
            if (fromLine > toLine || fromLine < 1) return string.Empty;
            toLine = Math.Min(toLine, lines.Length);
            var slice = lines.Skip(fromLine - 1).Take(toLine - fromLine + 1).ToList();
            var text = string.Join("\n", slice);
            if (text.Length <= AntecedentesMaxCharsPerSide) return text;

            // Recorta conservando el extremo más cercano al bloque (el final si son antecedentes
            // "antes", el inicio si son antecedentes "después") — es la parte con más chance de
            // contener la variable/ciclo abierto relevante para el bloque que se va a generar.
            return fromEnd
                ? "(...)\n" + text.Substring(text.Length - AntecedentesMaxCharsPerSide)
                : text.Substring(0, AntecedentesMaxCharsPerSide) + "\n(...)";
        }

        private static GxPartKind? ToPartKind(string partName)
        {
            switch (partName)
            {
                case GxPart.Source: return GxPartKind.Source;
                case GxPart.Rules:  return GxPartKind.Rules;
                case GxPart.Events: return GxPartKind.Events;
                default: return null;
            }
        }

        // Mismo criterio de lectura que ExecutionEngine.ReadPartContent (duplicado a propósito, mismo
        // motivo que DryRunTempPrefix: evita una dependencia cruzada por una tabla de 3 entradas).
        private static string ReadPartContent(IGxToolsWrapper tools, SessionContext session,
            string objName, string objType, string partName)
        {
            string readTool, resultKey;
            switch (partName)
            {
                case GxPart.Source: readTool = "get_source_part"; resultKey = "source"; break;
                case GxPart.Rules:  readTool = "get_rules_part";  resultKey = "rules";  break;
                case GxPart.Events: readTool = "get_events_part"; resultKey = "events"; break;
                default: return string.Empty;
            }

            try
            {
                var result = tools.Invoke(readTool, new Dictionary<string, object>
                {
                    { "objectName", objName },
                    { "objectType", objType }
                }, session);

                if (!result.Success || result.Data == null) return string.Empty;

                var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result.Data));
                return jObj[resultKey]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[ChunkedWriteOrchestrator] No se pudo leer '{partName}' de '{objType}:{objName}': {ex.Message}");
                return string.Empty;
            }
        }
    }
}
