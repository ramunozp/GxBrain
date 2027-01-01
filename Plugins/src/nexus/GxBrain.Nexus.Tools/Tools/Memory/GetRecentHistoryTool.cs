using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Memory
{
    public class GetRecentHistoryTool : KbToolBase
    {
        private const int MaxCount = 20;

        private readonly IMemoryService _memory;

        public GetRecentHistoryTool(IMemoryService memory)
        {
            _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        }

        public override string Name => "get_recent_history";

        public override string Description =>
            "Retorna las últimas N interacciones de la sesión actual, ordenadas de más reciente a más antigua. " +
            "Usar cuando el usuario pide repetir la última petición, ver qué hizo recién, o referenciar algo reciente.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("count", "integer",
                "Número de interacciones recientes a retornar (máximo 20).", 5)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            int count = Math.Min(GetInt(parameters, "count", 5), MaxCount);

            Log.Info($"[Sesión {session.SessionId}] get_recent_history count={count}.");
            try
            {
                // Una de más para saber si hay otras sin tener que contar todo el historial.
                var entries = ListCut.TakeProbing(
                    n => _memory.GetRecentHistory(session.SessionId, n), count, out bool truncated);
                Log.Info($"[Sesión {session.SessionId}] get_recent_history retornó {entries.Count} entrada(s).");

                // En el tope de la tool, pedir más no sirve.
                var message = count < MaxCount
                    ? ListCut.MoreMessage(entries.Count, "count") + $" (máximo {MaxCount})"
                    : $"Se muestran {entries.Count} y hay más; es el máximo de esta tool, usa search_history para buscar las anteriores";

                return ToolResult.Ok(ListCut.DescribeUnknownTotal(new
                {
                    count = entries.Count,
                    history = entries.Select(e => new
                    {
                        id         = e.Id,
                        prompt     = e.PromptText,
                        response   = TryExtractExplanation(e.ResponseText),
                        objectType = e.ObjectType,
                        createdAt  = e.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss")
                    }).ToList()
                }, truncated, message));
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_recent_history.", ex);
                throw;
            }
        }

        private static string TryExtractExplanation(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return json;
            try
            {
                var obj = JObject.Parse(json);
                return obj["explanation"]?.ToString() ?? json;
            }
            catch
            {
                return json;
            }
        }
    }
}
