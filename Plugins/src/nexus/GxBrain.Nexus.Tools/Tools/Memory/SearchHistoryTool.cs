using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Memory
{
    public class SearchHistoryTool : KbToolBase
    {
        private readonly IMemoryService _memory;

        public SearchHistoryTool(IMemoryService memory)
        {
            _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        }

        public override string Name => "search_history";

        public override string Description =>
            "Busca en el historial de conversación de la sesión actual usando Full-Text Search. " +
            "Usar cuando el usuario pide recordar, referenciar o encontrar algo dicho anteriormente en la sesión.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("query", "string",
                "Término o frase a buscar en el historial de la sesión."),
            Optional("max_results", "integer",
                "Número máximo de resultados a retornar.", 5)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string query      = GetString(parameters, "query");
            int    maxResults = GetInt(parameters, "max_results", 5);

            Log.Info($"[Sesión {session.SessionId}] search_history query='{query}' max={maxResults}.");
            try
            {
                // Una de más para saber si hay otras sin tener que contar todo el historial.
                var entries = ListCut.TakeProbing(
                    n => _memory.SearchHistory(session.SessionId, query, n), maxResults, out bool truncated);
                Log.Info($"[Sesión {session.SessionId}] search_history retornó {entries.Count} resultado(s).");

                return ToolResult.Ok(ListCut.DescribeUnknownTotal(new
                {
                    count = entries.Count,
                    results = entries.Select(e => new
                    {
                        id          = e.Id,
                        prompt      = e.PromptText,
                        response    = e.ResponseText,
                        objectType  = e.ObjectType,
                        createdAt   = e.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss")
                    }).ToList()
                }, truncated, ListCut.MoreMessage(entries.Count, "max_results")));
            }
            catch (Exception ex)
            {
                Log.Error("Error en search_history.", ex);
                throw;
            }
        }
    }
}
