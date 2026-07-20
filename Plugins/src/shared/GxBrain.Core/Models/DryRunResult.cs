using System;
using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    /// <summary>Resultado de validar las actions contra la KB antes de aplicarlas (plan §5).</summary>
    public class DryRunResult
    {
        public bool Executable { get; set; } = true;
        public List<string> Errores { get; set; } = new List<string>();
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

        // Pedido explícito del usuario (2026-07-19): dependencias reales (atributos nuevos sobre un
        // objeto YA EXISTENTE) que ValidateStrong comprometió REAL contra la KB durante ESTA validación
        // (ver DryRunEngine.TryValidateAndCommitRealDependency) — objectName -> lista de nombres de
        // atributo GLOBALES nuevos (attributeCreated=true) creados para esa dependencia. Solo se llena
        // cuando 'Executable'=true (si falló, ValidateStrong ya los revirtió él mismo antes de volver).
        // El llamador (GxBrainCoordinator) lo usa para poder deshacer estos commits si el usuario
        // RECHAZA la tarjeta del plan después — sin esto, un plan rechazado podía dejar un atributo real
        // de más en la KB, sin que nadie lo supiera limpiar.
        public Dictionary<string, List<string>> RealDependencyCommits { get; set; } =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }
}
