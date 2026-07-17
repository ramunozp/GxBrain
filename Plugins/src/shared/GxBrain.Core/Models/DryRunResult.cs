using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    /// <summary>Resultado de validar las actions contra la KB antes de aplicarlas (plan §5).</summary>
    public class DryRunResult
    {
        public bool Executable { get; set; } = true;
        public List<string> Errores { get; set; } = new List<string>();
        public string DryRunNivel { get; set; } = "barato";   // "barato" | "fuerte"
    }
}
