using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Artech.Genexus.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>Un valor de dominio enumerado y las reglas que GeneXus exige para aceptarlo.</summary>
    public sealed class EnumValueSpec
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public string Description { get; set; }

        private static readonly Regex ValidName = new Regex("^[a-z][a-z0-9_]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Acepta una lista de {name, value, description} (objeto o JSON) o el texto "Valor:Descripcion, ...".
        /// Devuelve el error o null; 'values' queda null si no se pidió nada.
        /// </summary>
        public static string TryParse(object raw, out List<EnumValueSpec> values)
        {
            values = null;
            if (raw == null) return null;
            var text = (raw as string ?? JsonConvert.SerializeObject(raw)).Trim();
            if (text.Length == 0) return null;

            var list = new List<EnumValueSpec>();
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                JArray array;
                try { array = JArray.Parse(text); }
                catch (JsonReaderException ex) { return $"'enumValues' no es una lista JSON válida: {ex.Message}"; }
                foreach (var item in array)
                {
                    if (!(item is JObject o))
                        return "Cada elemento de 'enumValues' debe ser un objeto {\"name\":..., \"value\":..., \"description\":...}.";
                    string Read(string key) => o.GetValue(key, StringComparison.OrdinalIgnoreCase)?.ToString();
                    list.Add(new EnumValueSpec { Name = Read("name"), Value = Read("value"), Description = Read("description") });
                }
            }
            else
            {
                foreach (var pair in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var i = pair.IndexOf(':');
                    if (i < 0) return $"Valor enumerado '{pair.Trim()}' sin formato \"Valor:Descripcion\".";
                    list.Add(new EnumValueSpec { Value = pair.Substring(0, i), Description = pair.Substring(i + 1) });
                }
            }

            if (list.Count == 0) return "'enumValues' no trae ningún valor.";
            foreach (var v in list)
            {
                v.Value = Unquote(v.Value?.Trim());
                if (string.IsNullOrEmpty(v.Value)) return "Todos los valores enumerados necesitan 'value'.";
                v.Name = string.IsNullOrWhiteSpace(v.Name) ? ToName(v.Description, v.Value) : v.Name.Trim();
                v.Description = string.IsNullOrWhiteSpace(v.Description) ? v.Name : v.Description.Trim();
            }
            values = list;
            return null;
        }

        /// <summary>Error si los valores no sirven para el tipo base del dominio, o null.</summary>
        public static string Validate(IReadOnlyList<EnumValueSpec> values, eDBType type, int length, int decimals, bool signed)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var descriptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in values)
            {
                if (!ValidName.IsMatch(v.Name))
                    return $"Nombre de valor enumerado inválido: '{v.Name}' (letras, números y '_', empieza con letra, sin acentos).";
                if (!names.Add(v.Name)) return $"Nombre de valor enumerado repetido: '{v.Name}'.";
                if (!descriptions.Add(v.Description)) return $"Descripción de valor enumerado repetida: '{v.Description}'.";
                if (!stored.Add(v.Value)) return $"Valor enumerado repetido: '{v.Value}'.";

                bool textType = type == eDBType.CHARACTER || type == eDBType.VARCHAR || type == eDBType.LONGVARCHAR;
                if ((textType || type == eDBType.NUMERIC) && v.Value.Length > length)
                    return $"El valor '{v.Value}' no entra en el largo {length} del dominio.";
                if (type == eDBType.NUMERIC)
                {
                    if (!decimal.TryParse(v.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                        return $"El valor '{v.Value}' no es numérico y el dominio es Numeric.";
                    if (!signed && n < 0) return $"El valor '{v.Value}' es negativo y el dominio no tiene signo.";
                    var dot = v.Value.IndexOf('.');
                    if (dot >= 0 && v.Value.Length - dot - 1 > decimals)
                        return $"El valor '{v.Value}' tiene más decimales que los {decimals} del dominio.";
                }
            }
            return null;
        }

        private static string Unquote(string value)
        {
            if (value != null && value.Length >= 2 && (value[0] == '\'' || value[0] == '"') && value[value.Length - 1] == value[0])
                return value.Substring(1, value.Length - 2);
            return value;
        }

        // Nombre PascalCase sin acentos a partir de la descripción; si no sale uno válido, a partir del valor.
        private static string ToName(string description, string value)
        {
            var sb = new StringBuilder();
            bool upper = true;
            foreach (var c in (description ?? string.Empty).Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '_'))
                {
                    sb.Append(upper ? char.ToUpperInvariant(c) : c);
                    upper = false;
                }
                else upper = true;
            }
            var name = sb.ToString();
            if (ValidName.IsMatch(name)) return name;
            var fromValue = new string(value.Where(c => c < 128 && char.IsLetterOrDigit(c)).ToArray());
            return ValidName.IsMatch(fromValue) ? fromValue : "V" + fromValue;
        }
    }
}
