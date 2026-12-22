using System.Linq;
using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Formatea un <see cref="PatternInfo"/> a un bloque markdown breve para el contexto por prompt.
    /// Generado: patrón, instancia, padre, rol + advertencia. Padre: índice de objetos generados (sin árbol).
    /// Tope duro de <see cref="MaxChars"/> (8 KB).
    /// </summary>
    public static class PatternContextFormatter
    {
        public const int MaxChars = 8192;

        public static string Format(string objectName, PatternInfo p)
        {
            if (p == null) return null;
            var sb = new StringBuilder();
            if (p.IsGenerated)
            {
                sb.AppendLine($"Objeto '{objectName}' GENERADO por el patrón {p.Pattern}.");
                sb.AppendLine($"- Instancia: {p.InstanceName ?? "(desconocida)"}");
                sb.AppendLine($"- Padre: {p.Parent ?? "(desconocido)"}" + (string.IsNullOrEmpty(p.ParentType) ? "" : $" ({p.ParentType})"));
                sb.AppendLine($"- Rol: {p.Role ?? "(sin determinar)"}" + (string.IsNullOrEmpty(p.RoleSource) ? "" : $" [origen: {p.RoleSource}]"));
                sb.AppendLine("- ADVERTENCIA: objeto generado: los cambios se pierden al re-aplicar el patrón; edita la instancia o los eventos/reglas que el patrón permite.");
                if (!string.IsNullOrEmpty(p.Parent))
                    sb.AppendLine($"- Para leer la instancia: get_pattern_instance objectName={p.Parent}");
            }
            else
            {
                sb.AppendLine($"Objeto '{objectName}' es PADRE de una instancia del patrón {p.Pattern} ('{p.InstanceName}').");
                sb.AppendLine($"Objetos generados ({p.GeneratedObjects.Count}); no los edites directamente, se pierden al re-aplicar el patrón:");
                var shown = 0;
                foreach (var g in p.GeneratedObjects.OrderBy(g => g.Type, System.StringComparer.OrdinalIgnoreCase)
                                                    .ThenBy(g => g.Name, System.StringComparer.OrdinalIgnoreCase))
                {
                    var line = $"- {g.Name} ({g.Type}) rol: {g.Role ?? "?"}";
                    if (sb.Length + line.Length + 120 > MaxChars)
                    {
                        sb.AppendLine($"- ... y {p.GeneratedObjects.Count - shown} más (usa get_generated_objects_for_instance objectName={objectName}).");
                        break;
                    }
                    sb.AppendLine(line);
                    shown++;
                }
                sb.AppendLine($"Instancia completa: get_pattern_instance objectName={objectName} (usa path/maxDepth para acotar).");
            }
            var text = sb.ToString().TrimEnd();
            return text.Length > MaxChars ? text.Substring(0, MaxChars) : text;
        }
    }
}
