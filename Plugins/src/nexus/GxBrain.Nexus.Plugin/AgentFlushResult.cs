using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>Qué pasó con una acción puntual al vaciar el batch de un agente (issues #9 y #10).</summary>
    internal enum AgentActionOutcome
    {
        /// <summary>Se ejecutó y cambió algo en la KB.</summary>
        Applied,
        /// <summary>Se ejecutó sin error pero no cambió nada (duplicada: ya estaba propuesta/aplicada).</summary>
        NoOp,
        /// <summary>No se aplicó; el motivo está en <see cref="AgentActionResult.Reason"/>.</summary>
        Failed,
        /// <summary>Se devolvió al batch porque había otro flush en curso; se procesa en el próximo.</summary>
        Requeued
    }

    internal sealed class AgentActionResult
    {
        public ToolCallEntry Action { get; set; }
        public AgentActionOutcome Outcome { get; set; }
        public string Reason { get; set; }
    }

    /// <summary>
    /// Resultado de <c>FlushPendingBatchForObject</c>: detalle POR ACCIÓN, para que el llamador no
    /// tenga que elegir entre "todo aplicado" y "nada aplicado" ni salir antes de procesar el resto
    /// de las acciones del agente. Conserva las propiedades del resultado anterior (Applied, Attempted,
    /// ActionCount, Actions, Error) para no cambiar a los consumidores.
    /// </summary>
    internal sealed class AgentFlushResult
    {
        public const string BusyReason = "otro flush/corrección en curso";

        public List<AgentActionResult> Results { get; } = new List<AgentActionResult>();

        /// <summary>Acciones originales del batch (sin validar) que este flush consumió o reencoló.</summary>
        public List<ToolCallEntry> Consumed { get; } = new List<ToolCallEntry>();

        public bool Applied => Results.Any(r => r.Outcome == AgentActionOutcome.Applied);
        public bool Attempted => Results.Count > 0;
        public int ActionCount => Results.Count(r => r.Outcome == AgentActionOutcome.Applied);

        /// <summary>Acciones realmente aplicadas (para reabrir objetos y documentar); si no hubo, las originales.</summary>
        public List<ToolCallEntry> Actions
        {
            get
            {
                var applied = ActionsWith(AgentActionOutcome.Applied);
                return applied.Count > 0 ? applied : Consumed;
            }
        }

        /// <summary>Primer motivo de fallo/reencolado; null si no hubo (solo duplicados o todo aplicado).</summary>
        public string Error =>
            Results.FirstOrDefault(r => r.Outcome == AgentActionOutcome.Failed)?.Reason
            ?? Results.FirstOrDefault(r => r.Outcome == AgentActionOutcome.Requeued)?.Reason;

        public List<ToolCallEntry> ActionsWith(AgentActionOutcome outcome) =>
            Results.Where(r => r.Outcome == outcome).Select(r => r.Action).ToList();

        public static AgentFlushResult Empty() => new AgentFlushResult();

        /// <summary>Todas las acciones con el mismo resultado (rechazo de validación, fallo de ejecución, reencolado).</summary>
        public static AgentFlushResult AllWith(List<ToolCallEntry> actions, AgentActionOutcome outcome, string reason)
        {
            var r = new AgentFlushResult();
            foreach (var a in actions ?? new List<ToolCallEntry>())
            {
                r.Consumed.Add(a);
                r.Results.Add(new AgentActionResult { Action = a, Outcome = outcome, Reason = reason });
            }
            return r;
        }

        /// <summary>
        /// Clasifica lo ejecutado. <paramref name="exec"/>.ExecutedTools/ResultData van alineados con
        /// <paramref name="validated"/> (ExecutionEngine es atómico: si falló algo, no llega aquí).
        /// </summary>
        public static AgentFlushResult FromExecution(List<ToolCallEntry> original,
            List<ToolCallEntry> validated, ExecuteResult exec)
        {
            var r = new AgentFlushResult();
            r.Consumed.AddRange(original ?? new List<ToolCallEntry>());
            for (int i = 0; i < validated.Count; i++)
            {
                var action = validated[i];
                var outcome = AgentActionOutcome.Applied;
                string reason = null;
                if (string.Equals(action?.Tool, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                {
                    var data = exec?.ResultData != null && i < exec.ResultData.Count ? exec.ResultData[i] : null;
                    if (HunksAppliedIsZero(data))
                    {
                        outcome = AgentActionOutcome.NoOp;
                        reason = "ya estaba propuesta (duplicada)";
                    }
                }
                r.Results.Add(new AgentActionResult { Action = action, Outcome = outcome, Reason = reason });
            }
            return r;
        }

        private static bool HunksAppliedIsZero(object data)
        {
            if (data == null) return false; // sin dato para verificar se asume aplicada (igual que ExecResultAppliedSomething)
            try
            {
                var jObj = JObject.Parse(JsonConvert.SerializeObject(data));
                var token = jObj["hunksApplied"];
                return token != null && token.ToObject<int>() == 0;
            }
            catch (Exception ex)
            {
                GxLogger.For<AgentFlushResult>().Warn($"[GxBrain] AgentFlushResult: no se pudo leer hunksApplied: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Clave normalizada tool + parámetros (orden de claves y espacios no importan; los valores
        /// JSON en texto se compactan) para reconocer la MISMA acción en listas distintas.
        /// </summary>
        public static string ActionKey(ToolCallEntry a)
        {
            if (a == null) return string.Empty;
            var parts = (a.Parameters ?? new Dictionary<string, object>())
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Key.ToLowerInvariant() + "=" + NormalizeValue(kv.Value));
            return (a.Tool ?? string.Empty).ToLowerInvariant() + "|" + string.Join("&", parts);
        }

        private static string NormalizeValue(object v)
        {
            var s = v?.ToString()?.Trim() ?? string.Empty;
            if (s.Length > 1 && (s[0] == '[' || s[0] == '{'))
            {
                try { return JToken.Parse(s).ToString(Formatting.None); }
                catch (Exception ex)
                {
                    GxLogger.For<AgentFlushResult>().Warn($"[GxBrain] AgentFlushResult: valor no es JSON válido, se compara como texto: {ex.Message}");
                }
            }
            return s;
        }
    }
}
