using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>Plantilla de un objeto generado declarada en la definición del patrón (PatternObject).</summary>
    public class PatternObjectTemplate
    {
        public string Id { get; set; }
        public string TypeName { get; set; }
        public string NameTemplate { get; set; }
        /// <summary>Atributo de la sección Objects de los settings (solo plantillas de settings).</summary>
        public string SettingsAttribute { get; set; }
        public bool FromSettingsXml { get; set; }
    }

    /// <summary>
    /// Deduce el rol (PatternObject.Id) de un objeto generado comparando su nombre y tipo con las plantillas
    /// de la definición ("WW{Parent.Name}", "ExportWW{Parent.Name}"...). Es una heurística de respaldo:
    /// el SDK no expone InstanceObjects desde el plugin. Varias plantillas pueden coincidir (el patrón
    /// repite plantillas), por eso devuelve todos los candidatos ordenados por especificidad.
    /// Sin tipos del SDK: se prueba sin el IDE.
    /// </summary>
    public static class PatternRoleMatcher
    {
        private static readonly Regex Placeholder = new Regex("\\{[^}]*\\}", RegexOptions.Compiled);

        public static List<string> Match(string parentName, string generatedType, string generatedName,
            IEnumerable<PatternObjectTemplate> templates)
        {
            var found = new List<KeyValuePair<int, string>>();
            if (templates == null || string.IsNullOrEmpty(generatedName)) return new List<string>();

            foreach (var t in templates)
            {
                if (t == null || string.IsNullOrEmpty(t.NameTemplate) || string.IsNullOrEmpty(t.Id)) continue;
                if (!string.IsNullOrEmpty(generatedType) && !string.IsNullOrEmpty(t.TypeName) &&
                    !string.Equals(generatedType, t.TypeName, StringComparison.OrdinalIgnoreCase)) continue;

                var re = BuildRegex(t.NameTemplate, parentName, out int specificity);
                if (re.IsMatch(generatedName))
                    found.Add(new KeyValuePair<int, string>(specificity, t.Id));
            }

            return found.OrderByDescending(k => k.Key)
                        .Select(k => k.Value)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
        }

        /// <summary>Resultado de resolver el rol: candidatos, origen ("settings" | "heuristic:name-template") y plantilla usada.</summary>
        public class RoleResult
        {
            public List<string> Roles = new List<string>();
            public string Source;
            public string Template;
        }

        /// <summary>
        /// Resuelve el rol: primero con las plantillas REALES de los settings de la KB (sufijo/prefijo configurables),
        /// luego con la plantilla de la definición; si ninguna coincide, Roles vacío.
        /// </summary>
        public static RoleResult Resolve(string parentName, string generatedType, string generatedName,
            IEnumerable<PatternObjectTemplate> settingsTemplates, IEnumerable<PatternObjectTemplate> defTemplates)
        {
            var res = new RoleResult();
            var s = settingsTemplates?.ToList() ?? new List<PatternObjectTemplate>();
            res.Roles = Match(parentName, generatedType, generatedName, s);
            if (res.Roles.Count > 0)
            {
                res.Source = "settings";
                res.Template = string.Join(" | ", s.Where(t => res.Roles.Contains(t.Id))
                    .Select(t => t.SettingsAttribute + "=" + (t.NameTemplate ?? "").Replace("{Parent.Name}", PatternSettingsNaming.ObjectMarker)));
                return res;
            }
            var d = defTemplates?.ToList() ?? new List<PatternObjectTemplate>();
            res.Roles = Match(parentName, generatedType, generatedName, d);
            if (res.Roles.Count > 0)
            {
                res.Source = "heuristic:name-template";
                res.Template = string.Join(" | ", d.Where(t => res.Roles.Contains(t.Id)).Select(t => t.Id + "=" + t.NameTemplate));
            }
            return res;
        }

        private static Regex BuildRegex(string template, string parentName, out int specificity)
        {
            specificity = 0;
            var sb = new System.Text.StringBuilder("^");
            int pos = 0;
            foreach (Match m in Placeholder.Matches(template))
            {
                var literal = template.Substring(pos, m.Index - pos);
                sb.Append(Regex.Escape(literal));
                specificity += literal.Length;
                if (m.Value.Equals("{Parent.Name}", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(parentName))
                {
                    sb.Append(Regex.Escape(parentName));
                    specificity += parentName.Length;
                }
                else
                {
                    sb.Append(".+");
                }
                pos = m.Index + m.Length;
            }
            var tail = template.Substring(pos);
            sb.Append(Regex.Escape(tail));
            specificity += tail.Length;
            sb.Append("$");
            return new Regex(sb.ToString(), RegexOptions.IgnoreCase);
        }
    }
}
