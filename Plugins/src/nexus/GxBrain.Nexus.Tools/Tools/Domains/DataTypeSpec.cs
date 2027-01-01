using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Artech.Genexus.Common;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>Tipo de dato pedido: tipo, largo, decimales y signo. Lo no pedido queda en null.</summary>
    public sealed class DataTypeSpec
    {
        public eDBType? Type { get; set; }
        public int? Length { get; set; }
        public int? Decimals { get; set; }
        public bool? Signed { get; set; }

        public bool IsEmpty => Type == null && Length == null && Decimals == null && Signed == null;

        private static readonly IReadOnlyDictionary<string, eDBType> Names =
            new Dictionary<string, eDBType>(StringComparer.OrdinalIgnoreCase)
            {
                { "Numeric", eDBType.NUMERIC },
                { "Character", eDBType.CHARACTER },
                { "Char", eDBType.CHARACTER },
                { "VarChar", eDBType.VARCHAR },
                { "LongVarChar", eDBType.LONGVARCHAR },
                { "Date", eDBType.DATE },
                { "DateTime", eDBType.DATETIME },
                { "Boolean", eDBType.Boolean },
                { "GUID", eDBType.GUID }
            };

        // "Numeric(12.2)", "Numeric(12,2)", "Numeric(8-)", "VarChar(100)", "Date".
        private static readonly Regex Format =
            new Regex(@"^\s*([A-Za-z]+)\s*(?:\(\s*(\d+)\s*(?:[.,]\s*(\d+))?\s*(-)?\s*\))?\s*$", RegexOptions.CultureInvariant);

        public static bool UsesLength(eDBType type) =>
            type == eDBType.NUMERIC || type == eDBType.CHARACTER ||
            type == eDBType.VARCHAR || type == eDBType.LONGVARCHAR;

        /// <summary>Combina dataType ("VarChar(3)") con length/decimals/signed explícitos. Devuelve el error o null.</summary>
        public static string TryParse(string dataType, string length, string decimals, string signed, out DataTypeSpec spec)
        {
            spec = new DataTypeSpec();
            if (!string.IsNullOrWhiteSpace(dataType))
            {
                var m = Format.Match(dataType);
                if (!m.Success || !Names.TryGetValue(m.Groups[1].Value, out var type))
                    return $"Tipo de dato desconocido: '{dataType}'. Usa: {string.Join(", ", Names.Keys)} (ej: VarChar(40), Numeric(12.2)).";
                spec.Type = type;
                if (m.Groups[2].Success) spec.Length = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (m.Groups[3].Success) spec.Decimals = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                if (m.Groups[4].Success) spec.Signed = true;
            }

            if (!string.IsNullOrWhiteSpace(length))
            {
                if (!int.TryParse(length.Trim(), out var l) || l <= 0) return $"'length' debe ser un entero mayor que 0 (llegó '{length}').";
                spec.Length = l;
            }
            if (!string.IsNullOrWhiteSpace(decimals))
            {
                if (!int.TryParse(decimals.Trim(), out var d) || d < 0) return $"'decimals' debe ser un entero de 0 o más (llegó '{decimals}').";
                spec.Decimals = d;
            }
            if (!string.IsNullOrWhiteSpace(signed))
            {
                if (!bool.TryParse(signed.Trim(), out var s)) return $"'signed' debe ser true o false (llegó '{signed}').";
                spec.Signed = s;
            }
            return null;
        }

        /// <summary>Diferencias entre lo pedido y lo que quedó, o null si coincide.</summary>
        public string Mismatch(eDBType type, int length, int decimals, bool signed)
        {
            var diffs = new List<string>();
            if (Type != null && type != Type.Value) diffs.Add($"tipo: se pidió {Type}, quedó {type}");
            var effective = Type ?? type;
            if (Length != null && UsesLength(effective) && length != Length.Value) diffs.Add($"largo: se pidió {Length}, quedó {length}");
            if (Decimals != null && effective == eDBType.NUMERIC && decimals != Decimals.Value) diffs.Add($"decimales: se pidió {Decimals}, quedó {decimals}");
            if (Signed != null && effective == eDBType.NUMERIC && signed != Signed.Value) diffs.Add($"signo: se pidió {Signed}, quedó {signed}");
            return diffs.Count == 0 ? null : string.Join("; ", diffs);
        }
    }
}
