using System;
using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    /// <summary>Resultado de validar las actions contra la KB antes de aplicarlas (plan §5).</summary>
    public class DryRunResult
    {
        public bool Executable { get; set; } = true;
        public List<string> Errores { get; set; } = new List<string>();
        /// <summary>Lo que no bloquea pero no se debe callar (errores previos, revisión incompleta).</summary>
        public List<string> Avisos { get; set; } = new List<string>();
        public string DryRunNivel { get; set; } = "barato";   // "barato" | "fuerte"

        // Huella (hash) de las acciones de CADA grupo (objectName) validado en esta corrida, y los
        // errores puntuales que le correspondieron a ese grupo. Un ValidateStrong POSTERIOR puede
        // pasar este mismo resultado como 'previousResult' para saltear grupos cuyas acciones no
        // cambiaron un carácter — evita recrear+destruir el objeto temporal en el SDK real cuando
        // Sentinel corrige un plan de varios objetos pero solo uno de ellos cambió entre ciclos.
        public Dictionary<string, string> GroupActionsHash { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> GroupErrors { get; set; } =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }
}
