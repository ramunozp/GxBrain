using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Core.Validation
{
    public class PreValidationError
    {
        public int ActionIndex { get; set; }
        public int AttributeSubIndex { get; set; } = -1;
        public string ToolName { get; set; }
        public string Issue { get; set; }
        public bool IsBlocking { get; set; }

        // Regla que generó el error (ej. "R5" = referencias de código). Permite que la revalidación
        // de sintaxis descarte solo los errores de su propia regla y no otros bloqueos del plan.
        public string Rule { get; set; }

        // true cuando la verificación no pudo completarse (consulta fallida/dato nulo/excepción):
        // es una advertencia de "no se pudo verificar", no un hallazgo confirmado.
        public bool IsInconclusive { get; set; }
    }

    public class PreValidationResult
    {
        public List<PreValidationError> Errors { get; set; } = new List<PreValidationError>();

        // Índices de 'actions' a descartar en silencio ANTES del DryRun, en vez de rechazar todo
        // el plan (pedido explícito del usuario, 2026-07-29): reservado para patrones 100%
        // determinísticos donde NUNCA hay un caso legítimo (ej. agregar/quitar a mano la PK
        // auto-generada de una Transaction) — no hace falta que el LLM "aprenda" nada, alcanza con
        // sacar esa acción puntual y seguir. El resto de los errores (dataType faltante, objeto
        // duplicado, etc.) sigue rechazando todo el plan como antes, porque ahí SÍ hace falta que
        // el LLM decida cómo corregir.
        public List<int> ActionsToStrip { get; set; } = new List<int>();

        public bool HasBlockingErrors => Errors.Any(e => e.IsBlocking);

        public string FormatForLlm()
        {
            var sb = new StringBuilder();
            var blocking = Errors.Where(e => e.IsBlocking).ToList();
            var warnings = Errors.Where(e => !e.IsBlocking).ToList();

            if (blocking.Count > 0)
            {
                sb.AppendLine("ERRORES en el plan (corrígelos y reenvía):");
                foreach (var e in blocking)
                    sb.AppendLine($"  - Acción {e.ActionIndex + 1} ({e.ToolName}): {e.Issue}");
            }
            if (warnings.Count > 0)
            {
                if (blocking.Count > 0) sb.AppendLine();
                sb.AppendLine("ADVERTENCIAS:");
                foreach (var w in warnings)
                    sb.AppendLine($"  - Acción {w.ActionIndex + 1} ({w.ToolName}): {w.Issue}");
            }
            return sb.ToString().Trim();
        }
    }
}
