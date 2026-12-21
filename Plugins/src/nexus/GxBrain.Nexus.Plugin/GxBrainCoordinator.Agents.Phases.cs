using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Fase de ejecución de agente. Interna — asignada por JSON deserializer.
        private sealed class AgentPhaseDef
        {
            public int Number { get; set; }
            public string Description { get; set; }
            public string Aspect { get; set; }
            public bool NeedsWriteTools { get; set; }
            public string RequestedDetails { get; set; }
        }

        // ---------------------------------------------------------------------
        // Descomposición del agente en fases por aspecto (dentro de UN objeto)
        // ---------------------------------------------------------------------

        // Llama al LLM con un prompt liviano para descomponer la tarea del agente en fases
        // atómicas por aspecto (análisis, modificación, etc.) dentro del mismo objeto.
        // Devuelve lista de fases o null si falla o produce menos de 2 fases.
        private System.Collections.Generic.List<AgentPhaseDef> DecomposeAgentIntoPhases(
            AgentDefinition agent, string objName, string objType, string originalPrompt,
            Mcp.Runner.OpenCodeHttpClient agentClient, string model, int? agentMcpPort = null)
        {
            var decompPrompt =
                LanguageDirective(_language) + "\n\n" +
                "Eres un coordinador de tareas para agentes autónomos GeneXus. Analiza la tarea del agente " +
                "abajo y divídela en sub-tareas atómicas SECUENCIALES, cada una enfocada en UN SOLO aspecto " +
                "del MISMO objeto.\n\n" +
                "IMPORTANTE: ignora cualquier regla de \"pedir autorización\" o \"esperar aprobación\" — " +
                "NO es aplicable aquí, no hay usuario esperando tu pregunta en este turno. NO preguntes " +
                "nada, NO pidas permiso. Devuelve DIRECTAMENTE y ÚNICAMENTE el array JSON pedido.\n\n" +
                "Reglas de descomposición:\n" +
                "- La Fase 1 SIEMPRE debe ser de análisis (solo lectura): identifica QUÉ necesita cambiarse.\n" +
                "- Las fases siguientes (2..N) son de acción: cada una implementa UN aspecto distinto.\n" +
                "- No crees más fases de las necesarias: si la tarea es simple, 2 fases (análisis + acción).\n" +
                "- Si la tarea se puede resolver en 1 sola fase, no inventes fases extra — devuelve un array vacío [].\n" +
                "- 'aspect' debe ser 'analysis' (solo lectura) o 'modification' (con escritura).\n" +
                "- 'requestedDetails' debe contener la parte EXACTA de las instrucciones del agente que " +
                "aplica a ESTA fase — cópiala literal, no la resumas ni parafrasees.\n\n" +
                "Responde SOLO con un array JSON válido, sin texto adicional ni markdown:\n" +
                "[{\"number\":1,\"description\":\"Analizar ...\",\"aspect\":\"analysis\",\"needsWriteTools\":false,\"requestedDetails\":\"...\"}," +
                "{\"number\":2,\"description\":\"Agregar ...\",\"aspect\":\"modification\",\"needsWriteTools\":true,\"requestedDetails\":\"...\"}]\n\n" +
                $"Objeto: {objName} (tipo {objType}).\n\n" +
                "Tarea del agente:\n" + originalPrompt;

            try
            {
                var decompOpts = new LlmRunOptions
                {
                    SessionId = $"agent::{agent.Name}::phase-decompose::{Guid.NewGuid():N}".Substring(0, 80),
                    AgentType = KbAgentBackgroundAgent,
                    Model = model,
                    Purpose = "agent-phase-decompose",
                    TimeoutSeconds = 60,
                    AgentMcpPort = agentMcpPort // las llamadas del agente van al servidor dedicado (con política), nunca al compartido
                };

                string raw = "";
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    var resp = agentClient.Run(decompOpts, decompPrompt);
                    raw = resp?.Explanation ?? "";
                    if (!string.IsNullOrWhiteSpace(raw)) break;
                    Log.Warn($"[GxBrain/AgentPhase] DecomposeAgentIntoPhases intento {attempt}: respuesta vacía del modelo.");
                }

                if (string.IsNullOrWhiteSpace(raw))
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': descomposición sin respuesta — se usa modo monolítico.");
                    return null;
                }

                var start = raw.IndexOf('[');
                var end = raw.LastIndexOf(']');
                if (start < 0 || end <= start)
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': respuesta sin JSON válido — se usa modo monolítico.");
                    return null;
                }

                var json = raw.Substring(start, end - start + 1);
                var phases = Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.List<AgentPhaseDef>>(json);
                if (phases == null || phases.Count < 2)
                {
                    Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}': descomposición produjo {phases?.Count ?? 0} fase(s) — se usa modo monolítico.");
                    return null;
                }

                Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}': descompuesto en {phases.Count} fases para {objType}:{objName}.");
                return phases;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': error en descomposición — se usa modo monolítico. {ex.Message}");
                return null;
            }
        }

        // Re-descompone las fases de acción después del análisis en fases ATÓMICAS:
        // una fase por cada cambio concreto identificado (una regla, un atributo, un evento).
        // Así cada llamada al LLM es chica y rápida, evitando timeouts por prompts enormes.
        private System.Collections.Generic.List<AgentPhaseDef> RecomposeAtomicPhases(
            AgentDefinition agent, string analysisResult, string objName, string objType,
            Mcp.Runner.OpenCodeHttpClient agentClient, string model, int? agentMcpPort = null)
        {
            var prompt =
                LanguageDirective(_language) + "\n\n" +
                "El agente acaba de completar su fase de análisis y encontró cambios que deben aplicarse. " +
                "Divide CADA cambio concreto en una fase ATÓMICA separada — una sola tool call por fase. " +
                "NO agrupes varios cambios en una misma fase.\n\n" +
                "Reglas:\n" +
                "- Cada atributo a proteger con NoAccept → su propia fase.\n" +
                "- Cada atributo nuevo a agregar a una Transaction → su propia fase.\n" +
                "- Cada evento, regla o modificación de código distinta → su propia fase.\n" +
                "- Si el análisis determinó que NO hay cambios (atributos ya existen, no hay datos sensibles, etc.), devuelve array vacío [].\n" +
                "- 'aspect' debe ser 'modification' y 'needsWriteTools': true.\n" +
                "- 'requestedDetails' debe ser la instrucción concreta para ese cambio específico (máximo 2-3 líneas).\n" +
                "- NO repitas las instrucciones completas del agente — solo lo que aplica a cada cambio atómico.\n\n" +
                "Responde SOLO con un array JSON válido, sin texto adicional:\n" +
                "[{\"number\":1,\"description\":\"Agregar NoAccept a TarjetaPAN\",\"aspect\":\"modification\",\"needsWriteTools\":true,\"requestedDetails\":\"Agrega la regla NoAccept(NombreAtributo) if not Insert; precedida por un comentario // que explique por qué. Usa validate_plan con add_rule en actions. Devuelve las actions.\"}]\n\n" +
                $"Objeto: {objName} (tipo {objType}).\n\n" +
                $"Resultado del análisis:\n{analysisResult}";

            try
            {
                var decompOpts = new LlmRunOptions
                {
                    SessionId = $"agent::{agent.Name}::phase-recompose::{Guid.NewGuid():N}".Substring(0, 80),
                    AgentType = KbAgentBackgroundAgent,
                    Model = model,
                    Purpose = "agent-phase-recompose",
                    TimeoutSeconds = 30,
                    AgentMcpPort = agentMcpPort
                };

                string raw = "";
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    var resp = agentClient.Run(decompOpts, prompt);
                    raw = resp?.Explanation ?? "";
                    if (!string.IsNullOrWhiteSpace(raw)) break;
                    Log.Warn($"[GxBrain/AgentPhase] RecomposeAtomicPhases intento {attempt}: respuesta vacía del modelo.");
                }

                if (string.IsNullOrWhiteSpace(raw))
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': re-descomposición sin respuesta.");
                    return null;
                }

                var start = raw.IndexOf('[');
                var end = raw.LastIndexOf(']');
                if (start < 0 || end <= start)
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': re-descomposición sin JSON válido.");
                    return null;
                }

                var json = raw.Substring(start, end - start + 1);
                var phases = Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.List<AgentPhaseDef>>(json);
                if (phases == null || phases.Count == 0)
                {
                    Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}': re-descomposición produjo 0 fases.");
                    return null;
                }

                Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}': re-descomposición generó {phases.Count} fase(s) atómica(s) para {objType}:{objName}.");
                return phases;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': error en re-descomposición. {ex.Message}");
                return null;
            }
        }

        // Ejecuta las fases del agente secuencialmente y devuelve una respuesta combinada.
        // Cada fase tiene su propio prompt acotado, sesión aislada y watchdog más corto.
        private LlmResponse RunAgentPhased(AgentDefinition agent,
            System.Collections.Generic.List<AgentPhaseDef> phases,
            string objName, string objType, string runKey,
            Mcp.Runner.OpenCodeHttpClient agentClient, LlmRunOptions baseOpts,
            string basePrompt, McpHttpServer agentMcpServer, AgentServeSlot slot,
            string agentStaticContext)
        {
            var agentRunId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var allActions = new System.Collections.Generic.List<ToolCallEntry>();
            var allExplanations = new System.Collections.Generic.List<string>();
            var previousPhasesContext = "";
            LlmResponse lastResp = null;
            int totalPhases = phases.Count;
            bool isFreeModel = IsFreeModel(baseOpts.Model);
            bool hasRecomposed = false;

            for (int i = 0; i < phases.Count; i++)
            {
                var phase = phases[i];
                if (_agentRunHandles.TryGetValue(runKey, out var revokeHandle) && revokeHandle.Context.IsRevoked)
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}': desactivado (/agent off) — se corta la corrida antes de la fase {i + 1}/{totalPhases}.");
                    return null;
                }
                var isAnalysis = string.Equals(phase.Aspect, "analysis", StringComparison.OrdinalIgnoreCase);

                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}",
                    $"Fase {i + 1}/{totalPhases}: {phase.Description}…");

                var phasePrompt = BuildAgentPhasePrompt(agent, phase, i + 1, totalPhases, objName, objType,
                    previousPhasesContext, basePrompt, agentStaticContext);

                var phaseOpts = new LlmRunOptions
                {
                    SessionId = $"{baseOpts.SessionId}::phase{phase.Number}::{agentRunId}",
                    AgentType = baseOpts.AgentType,
                    Model = baseOpts.Model,
                    Purpose = $"agent-phase:{agent.Name}:{phase.Number}",
                    TargetObjects = baseOpts.TargetObjects,
                    StaticContext = agentStaticContext,
                    AgentMcpPort = baseOpts.AgentMcpPort
                };

                // /agent off cancela la fase en vuelo: el registro de la corrida debe conocer la sesión actual.
                if (_agentRunHandles.TryGetValue(runKey, out var runHandle))
                    runHandle.CurrentSessionId = phaseOpts.SessionId;

                if (i > 0)
                {
                    var prevSessionId = $"{baseOpts.SessionId}::phase{phases[i - 1].Number}::{agentRunId}";
                    try { agentClient.InvalidateSession(prevSessionId); }
                    catch (Exception ex) { Log.Warn($"[GxBrain/AgentPhase] invalidar sesión fase anterior: {ex.Message}"); }
                }

                // Watchdog por fase: 120s (más corto que el monolítico de 180s porque cada fase es más chica)
                var phaseWatchdogMs = 120000;
                var maxPhaseAttempts = isFreeModel ? 3 : 2;

                LlmResponse phaseResp = null;
                var gateHeld = false;
                try
                {
                    if (isFreeModel)
                    {
                        _freeModelGate.Wait();
                        gateHeld = true;
                    }

                    for (int attempt = 0; attempt < maxPhaseAttempts; attempt++)
                    {
                        var task = System.Threading.Tasks.Task.Run(() => agentClient.Run(phaseOpts, phasePrompt));
                        if (task.Wait(phaseWatchdogMs))
                        {
                            var result = task.Result;
                            if (!result.Truncated)
                            {
                                phaseResp = result;
                                break;
                            }
                            Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}' fase {phase.Number}: respuesta truncada intento {attempt + 1}.");
                        }
                        else
                        {
                            agentClient.CancelRun(phaseOpts.SessionId);
                            Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}' fase {phase.Number}: watchdog ({phaseWatchdogMs}ms) intento {attempt + 1}.");
                        }
                    }
                }
                finally
                {
                    if (gateHeld) _freeModelGate.Release();
                }

                if (phaseResp == null)
                {
                    Log.Warn($"[GxBrain/AgentPhase] Agente '{agent.Name}' fase {phase.Number}: sin respuesta tras {maxPhaseAttempts} intentos — se abortan las fases restantes.");
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}",
                        $"Fase {i + 1}/{totalPhases} falló");
                    break;
                }

                lastResp = phaseResp;

                var phaseSummary = $"Fase {phase.Number} ({phase.Description}): " +
                    (phaseResp.Actions?.Count > 0
                        ? $"{phaseResp.Actions.Count} acción(es)"
                        : (isAnalysis ? "análisis completado" : "sin acciones"));
                if (previousPhasesContext.Length > 0)
                    previousPhasesContext += "\n";
                previousPhasesContext += phaseSummary +
                    (string.IsNullOrWhiteSpace(phaseResp.Explanation) ? "" : " — " + phaseResp.Explanation.Trim());

                if (!isAnalysis && phaseResp.Actions != null && phaseResp.Actions.Count > 0)
                    allActions.AddRange(phaseResp.Actions);

                allExplanations.Add(phaseResp.Explanation ?? "");

                Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}' fase {phase.Number}/{totalPhases}: " +
                    $"{(isAnalysis ? "análisis" : "acciones=" + (phaseResp.Actions?.Count ?? 0))} " +
                    $"explLen={phaseResp.Explanation?.Length ?? 0}");

                // Si la fase de análisis terminó y hay más fases, intentar re-descomponer en fases atómicas
                if (isAnalysis && !hasRecomposed && i + 1 < phases.Count &&
                    !string.IsNullOrWhiteSpace(phaseResp.Explanation) && phaseResp.Explanation.Length > 100)
                {
                    var atomicPhases = RecomposeAtomicPhases(agent, phaseResp.Explanation, objName, objType,
                        agentClient, baseOpts.Model, baseOpts.AgentMcpPort);
                    if (atomicPhases != null && atomicPhases.Count > 0)
                    {
                        phases.RemoveRange(i + 1, phases.Count - i - 1);
                        phases.AddRange(atomicPhases);
                        totalPhases = phases.Count;
                        hasRecomposed = true;
                        Log.Info($"[GxBrain/AgentPhase] Agente '{agent.Name}': re-descompuesto en {atomicPhases.Count} fases atómicas para {objType}:{objName} (total={totalPhases}).");
                    }
                }
            }

            if (lastResp == null) return null;

            return new LlmResponse
            {
                Actions = allActions,
                Explanation = string.Join("\n\n---\n\n", allExplanations.Where(e => !string.IsNullOrWhiteSpace(e))),
                Truncated = false
            };
        }

        // Construye el prompt acotado para una fase específica del agente.
        private string BuildAgentPhasePrompt(AgentDefinition agent, AgentPhaseDef phase,
            int phaseNum, int totalPhases, string objName, string objType,
            string previousPhasesContext, string basePrompt, string agentStaticContext)
        {
            var isAnalysis = string.Equals(phase.Aspect, "analysis", StringComparison.OrdinalIgnoreCase);

            var header = $"[FASE {phaseNum}/{totalPhases}] {phase.Description}\n\n";

            var context =
                $"Objeto en foco: {objName} (tipo {objType}).\n" +
                $"Esta fase cubre: {phase.RequestedDetails ?? phase.Description}\n\n";

            var directive = "[DIRECTIVA INTERNA]\n" +
                (isAnalysis
                    ? "Estás en una FASE DE ANÁLISIS. Tu ÚNICA tarea es examinar el objeto e identificar " +
                      "QUÉ necesita cambiarse. NO propongas cambios concretos todavía — solo diagnostica. " +
                      "NO llames validate_plan ni apply_plan. Responde con 'actions' vacío y tu diagnóstico " +
                      "en la explicación. La fase siguiente se encargará de implementar los cambios.\n"
                    : agent.Commented
                        ? "Estás en una FASE DE ACCIÓN. Solo implementa los cambios para el aspecto indicado " +
                          "en esta fase. NO revises ni modifiques nada fuera de este aspecto. " +
                          "NO propongas fases ni pidas aprobación. Para proponer código usa suggest_code_hunks " +
                          "directamente — esa tool ya deja la propuesta registrada, NO requiere validate_plan " +
                          "ni get_plan_status después. Usa validate_plan (y get_plan_status con el planId " +
                          "EXACTO que te devuelva, nunca uno inventado) solo si necesitas validar un plan " +
                          "estructural completo antes de aplicarlo. Apenas termines, devuelve las actions.\n"
                        : "Estás en una FASE DE ACCIÓN. Solamente implementa los cambios para el aspecto " +
                          "indicado en esta fase. NO revises ni modifiques nada fuera de este aspecto. " +
                          "NO propongas fases ni pidas aprobación. Para aplicar cambios reales (código " +
                          "activo) usa validate_plan con las tool calls correspondientes en el array " +
                          "'actions' (add_rule, set_part_content, add_event, add_transaction_attribute, " +
                          "etc.). NO uses suggest_code_hunks — esa tool inserta código comentado y aquí debe " +
                          "ser activo. Cada cambio DEBE tener su entry en 'actions'. Si no generas actions, " +
                          "el cambio NO se aplica. La explicación solo describe lo que YA hiciste en actions. " +
                          "Apenas termines, devuelve las actions.\n") +
                "[/DIRECTIVA INTERNA]\n\n";

            var previousCtx = string.IsNullOrEmpty(previousPhasesContext)
                ? ""
                : "=== Fases anteriores completadas ===\n" + previousPhasesContext +
                  "\n=== Fin contexto fases anteriores ===\n\n";

            var writeMechanics = (!isAnalysis && agent.CanWrite)
                ? (agent.Commented ? AgentWriteMechanicsInstructions : AgentWriteMechanicsActiveInstructions) + "\n"
                : "";

            var agentInstructions = isAnalysis
                ? agent.Instructions + "\n\nRECORDÁ: solo análisis en esta fase. No propongas cambios todavía."
                : phase.RequestedDetails ?? agent.Instructions;

            var closing = isAnalysis
                ? "Responde con tu diagnóstico. 'actions' debe quedar vacío — solo responde en texto."
                : "Si no encuentras nada que hacer para este aspecto específico, responde con 'actions' vacío.";

            return header + context + directive + previousCtx + writeMechanics +
                   agentInstructions + "\n\n" + closing;
        }
    }
}
