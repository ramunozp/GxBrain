using System.Collections.Generic;
using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Formatea un <see cref="FocusObjectContent"/> + referencias padre/hijo a markdown para la sección
    /// "Contenido del objeto" del contexto. Lógica pura.
    /// </summary>
    public static class FocusContentFormatter
    {
        public static string Format(FocusObjectContent content,
            IReadOnlyList<string> children, IReadOnlyList<string> parents)
        {
            if (content == null) return null;

            var sb = new StringBuilder();
            var module = string.IsNullOrEmpty(content.Module) ? "" : " — módulo " + content.Module;
            sb.AppendLine("Objeto en foco: " + content.Name + " (" + content.Type + ")" + module);
            sb.AppendLine("Llama a (sale, 1er nivel): " + Join(children));
            sb.AppendLine("Lo llama (entra, 1er nivel): " + Join(parents));

            foreach (var lvl in content.Levels)
            {
                sb.AppendLine();
                var table = string.IsNullOrEmpty(lvl.Table) ? "" : " [tabla: " + lvl.Table + "]";
                sb.AppendLine("Nivel «" + lvl.Name + "»" + table + ":");
                foreach (var a in lvl.Attributes)
                    sb.AppendLine("  - " + a.Name + ": " + a.DataType + Flags(a));

                if (lvl.Indexes.Count > 0)
                {
                    sb.AppendLine("  Índices:");
                    foreach (var ix in lvl.Indexes)
                        sb.AppendLine("    · " + ix.Name + " (" + ix.Type + "): " + string.Join(", ", ix.Members));
                }
            }

            foreach (var p in content.Parts)
            {
                if (string.IsNullOrWhiteSpace(p.Content)) continue;
                sb.AppendLine();
                sb.AppendLine(p.Title + ":");
                sb.AppendLine(p.Content.Trim());
            }

            return sb.ToString().TrimEnd();
        }

        private static string Flags(FocusAttribute a)
        {
            // PK y FK pueden coexistir (p.ej. la clave heredada del padre en un subnivel).
            var tags = new List<string>();
            if (a.IsPrimaryKey) tags.Add("PK");
            if (a.IsForeignKey)
                tags.Add(string.IsNullOrEmpty(a.ForeignKeyTarget) ? "FK" : "FK → " + a.ForeignKeyTarget);
            return tags.Count == 0 ? "" : " (" + string.Join(", ", tags) + ")";
        }

        private static string Join(IReadOnlyList<string> items)
            => (items == null || items.Count == 0) ? "(ninguna)" : string.Join(", ", items);
    }
}
