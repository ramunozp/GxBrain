using System.Text;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Render humano (.md) del manifiesto.</summary>
    public static class DesignDocRenderer
    {
        public static string Render(DesignManifest m)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# Diseño {m.Name}");
            sb.AppendLine();
            sb.AppendLine($"- Source: {m.Source}");
            sb.AppendLine($"- Base: {m.BaseStyle}");
            sb.AppendLine();
            sb.AppendLine("## Clases");
            sb.AppendLine();
            sb.AppendLine("| Clase | Control | Uso | Variantes |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var c in m.Classes)
            {
                var variants = c.Variants.Count > 0 ? string.Join(", ", c.Variants) : "-";
                sb.AppendLine($"| `{c.Name}` | {c.ControlType} | {c.Usage} | {variants} |");
            }
            return sb.ToString();
        }
    }
}
