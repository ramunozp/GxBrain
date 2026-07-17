using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IMemoryService
    {
        void SavePrompt(string sessionId, PromptEntry entry);
        IEnumerable<PromptEntry> SearchHistory(string sessionId, string query, int maxResults = 10);
        IEnumerable<PromptEntry> SearchHistoryByKb(string kbPath, string query, int maxResults = 3);
        IEnumerable<PromptEntry> GetRecentHistory(string sessionId, int count = 20);
        void CompactHistory(string sessionId);

        /// <summary>Estadísticas de uso del LLM (tokens/costo/ciclos). Sin sessionId, agrega toda la KB.</summary>
        UsageStats GetUsageStats(string sessionId = null);

        // ── Gestión de sesiones ───────────────────────────────────────────────
        // La sesión anterior NO se elimina — queda en DB como historial inactivo.

        /// <summary>Retorna la sesión activa para la KB. Si no existe, crea una nueva.</summary>
        string GetOrCreateSession(string kbPath);

        /// <summary>Igual que GetOrCreateSession pero con scope por environment.</summary>
        string GetOrCreateSessionWithEnv(string kbPath, string envPath);

        /// <summary>Crea una nueva sesión activa para la KB. La anterior queda como historial.</summary>
        string NewSession(string kbPath);

        /// <summary>Igual que NewSession pero con scope por environment.</summary>
        string NewSessionWithEnv(string kbPath, string envPath);

        /// <summary>Retorna el último modelo usado en la sesión, o null si no se registró.</summary>
        string GetLastModel(string sessionId);

        /// <summary>Persiste el modelo seleccionado para la sesión.</summary>
        void SetLastModel(string sessionId, string model);
    }
}
