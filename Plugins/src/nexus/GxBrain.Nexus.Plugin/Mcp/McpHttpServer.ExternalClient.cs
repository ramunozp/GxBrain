using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using GxBrain.Nexus.Plugin.Mcp.Protocol;

namespace GxBrain.Nexus.Plugin.Mcp
{
    // Estado y barreras de los clientes MCP externos (Claude Code, terminal): actividad, último get_context
    // y planes validados. Las reglas viven en McpContextGate y McpExternalWritePolicy.
    public partial class McpHttpServer
    {
        // Ticks UTC (0 = nunca). Interlocked: las requests llegan en hilos del ThreadPool.
        private long _lastExternalActivityTicks;
        private long _lastExternalContextTicks;

        private readonly ConcurrentDictionary<string, byte> _validatedPlanIds =
            new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Hora UTC del último tools/call de un cliente externo con sesión; null si no hubo.</summary>
        public DateTime? LastExternalActivityUtc => ReadUtc(ref _lastExternalActivityTicks);

        // Lee el tono vigente en el momento de cada respuesta; sin asignar (servidor de agente) no recuerda nada.
        private Func<string> _toneReminder;

        public void SetToneReminder(Func<string> toneReminder) => _toneReminder = toneReminder;

        // Recibe el parámetro newRequest de get_context (true = pedido nuevo). Sin asignar, el parámetro no hace nada.
        private Action<bool> _newRequestHandler;

        public void SetNewRequestHandler(Action<bool> handler) => _newRequestHandler = handler;

        // Texto que get_context antepone al contexto (aviso de solo lectura, una vez por pedido). Null = nada que añadir.
        private Func<string> _contextNoticeProvider;

        public void SetContextNoticeProvider(Func<string> provider) => _contextNoticeProvider = provider;

        private McpToolCallResult WithToneReminder(McpToolCallResult result, object rawParams, string callerOrigin)
        {
            if (_toneReminder == null || result == null) return result;
            try
            {
                var toolName = (rawParams as Newtonsoft.Json.Linq.JObject)?["name"]?.ToString();
                return McpToneReminder.Append(result, toolName, _agentContext != null, callerOrigin, _toneReminder());
            }
            catch (Exception ex)
            {
                // El recordatorio nunca debe hacer fallar la respuesta de la tool.
                Log.Warn("[MCP] No se pudo agregar el recordatorio de tono: " + ex.Message);
                return result;
            }
        }

        /// <summary>La llama el coordinador cuando validate_plan acepta un plan.</summary>
        public void RegisterValidatedPlan(string planId)
        {
            if (!string.IsNullOrWhiteSpace(planId)) _validatedPlanIds[planId] = 0;
        }

        private McpToolCallResult CheckExternalClient(McpToolCallParams call, string callerOrigin)
        {
            var isAgent = _agentContext != null;
            if (!McpContextGate.IsExternal(isAgent, callerOrigin)) return null;

            var now = _utcNow();
            Interlocked.Exchange(ref _lastExternalActivityTicks, now.Ticks);

            return McpContextGate.CheckBlocked(call.Name, call.Arguments, isAgent, callerOrigin,
                       ReadUtc(ref _lastExternalContextTicks), now)
                ?? McpExternalWritePolicy.CheckBlocked(call.Name, call.Arguments, isAgent, callerOrigin,
                       _validatedPlanIds.ContainsKey);
        }

        private void RecordExternalContext(string callerOrigin)
        {
            if (McpContextGate.IsExternal(_agentContext != null, callerOrigin))
                Interlocked.Exchange(ref _lastExternalContextTicks, _utcNow().Ticks);
        }

        private static DateTime? ReadUtc(ref long ticks)
        {
            var value = Interlocked.Read(ref ticks);
            return value == 0 ? (DateTime?)null : new DateTime(value, DateTimeKind.Utc);
        }
    }
}
