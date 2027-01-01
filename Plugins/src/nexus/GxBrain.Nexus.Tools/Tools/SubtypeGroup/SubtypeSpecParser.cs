using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.SubtypeGroup
{
    /// <summary>Un subtipo pedido: nombre nuevo y el atributo (o subtipo) del que deriva.</summary>
    public sealed class SubtypeSpec
    {
        public string Name { get; set; }
        public string Supertype { get; set; }
    }

    /// <summary>
    /// Lee la lista de subtipos de create_subtype_group. Acepta el formato de GeneXus
    /// "Sub1:Super1, Sub2:Super2" (separados por coma, punto y coma o salto de línea) y también un
    /// arreglo JSON, ya sea de textos "Sub:Super" o de objetos {"name","supertype"}.
    /// Puro (sin SDK): se prueba sin KB.
    /// </summary>
    public static class SubtypeSpecParser
    {
        /// <summary>Devuelve la lista, o null con <paramref name="error"/> si el texto no es válido.</summary>
        public static List<SubtypeSpec> Parse(string raw, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "'subtypes' está vacío. Formato: \"Subtipo1:Supertipo1, Subtipo2:Supertipo2\".";
                return null;
            }

            var items = new List<SubtypeSpec>();
            var text = raw.Trim();
            if (text.StartsWith("["))
            {
                JArray arr;
                try { arr = JArray.Parse(text); }
                catch (Exception ex)
                {
                    error = "'subtypes' parece JSON pero no se pudo leer: " + ex.Message;
                    return null;
                }
                foreach (var tok in arr)
                {
                    if (tok.Type == JTokenType.Object)
                        items.Add(new SubtypeSpec
                        {
                            Name      = (tok["name"] ?? tok["subtypeName"])?.ToString()?.Trim(),
                            Supertype = (tok["supertype"] ?? tok["superType"] ?? tok["baseType"])?.ToString()?.Trim()
                        });
                    else
                    {
                        var one = ParseOne(tok.ToString(), out error);
                        if (one == null) return null;
                        items.Add(one);
                    }
                }
            }
            else
            {
                foreach (var part in text.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (string.IsNullOrWhiteSpace(part)) continue;
                    var one = ParseOne(part, out error);
                    if (one == null) return null;
                    items.Add(one);
                }
            }

            error = Validate(items);
            return error == null ? items : null;
        }

        /// <summary>Reglas que no dependen de la KB: nombres presentes, sin repetidos, subtipo distinto de su supertipo.</summary>
        public static string Validate(IList<SubtypeSpec> items)
        {
            if (items == null || items.Count == 0)
                return "No hay subtipos. Formato: \"Subtipo1:Supertipo1, Subtipo2:Supertipo2\".";

            foreach (var s in items)
            {
                if (string.IsNullOrWhiteSpace(s.Name) || string.IsNullOrWhiteSpace(s.Supertype))
                    return $"Subtipo incompleto ('{s.Name}:{s.Supertype}'): cada subtipo necesita nombre y supertipo.";
                if (string.Equals(s.Name, s.Supertype, StringComparison.OrdinalIgnoreCase))
                    return $"El subtipo '{s.Name}' no puede derivar de sí mismo.";
            }

            var dup = items.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
                return $"El subtipo '{dup.Key}' está repetido: cada subtipo debe tener un nombre único.";
            return null;
        }

        private static SubtypeSpec ParseOne(string part, out string error)
        {
            error = null;
            var p = part.Trim();
            var idx = p.IndexOf(':');
            if (idx <= 0 || idx == p.Length - 1)
            {
                error = $"Subtipo '{p}' sin el formato 'Subtipo:Supertipo'.";
                return null;
            }
            return new SubtypeSpec { Name = p.Substring(0, idx).Trim(), Supertype = p.Substring(idx + 1).Trim() };
        }
    }
}
