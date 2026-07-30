using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    public class ExecuteResult
    {
        public bool Success { get; set; }
        public List<string> ExecutedTools { get; set; } = new List<string>();
        public string FailedTool { get; set; }
        public bool RolledBack { get; set; }
        public string Error { get; set; }

        // Data de cada ToolResult exitoso, en el mismo orden que ExecutedTools — permite al llamador
        // distinguir "se ejecutó sin error" de "realmente cambió algo" (ej. suggest_code_hunks puede
        // devolver éxito con hunksApplied=0 cuando todos los hunks ya estaban propuestos por otra
        // corrida — bug real, reportado 2026-07-22: la tarjeta del chat decía "dejé la sugerencia"
        // aunque el código no se había tocado, porque Execute() solo miraba result.Success).
        public List<object> ResultData { get; set; } = new List<object>();
    }
}
