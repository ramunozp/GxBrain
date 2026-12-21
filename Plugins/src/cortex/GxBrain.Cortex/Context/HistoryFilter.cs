using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Cortex.Context
{
    public static class HistoryFilter
    {
        public const int MaxFilteredChars = 3000;

        public static string BuildFilterPrompt(string historySummary, string userPrompt)
        {
            return
@"Del siguiente RESUMEN de conversación anterior, extrae SOLO los párrafos o frases que sean RELEVANTES para el nuevo pedido del usuario.
Si nada es relevante, devuelve la palabra 'NONE'.
NO agregues explicación, solo el texto filtrado.

RESUMEN:
" + (historySummary ?? "(vacío)") + @"

NUEVO PEDIDO:
" + (userPrompt ?? string.Empty);
        }

        public static string ParseFilterResponse(string response)
        {
            if (string.IsNullOrWhiteSpace(response)) return null;
            var trimmed = response.Trim();
            if (trimmed.Equals("NONE", System.StringComparison.OrdinalIgnoreCase)) return null;
            return trimmed.Length > MaxFilteredChars ? trimmed.Substring(0, MaxFilteredChars) + "..." : trimmed;
        }
    }
}
