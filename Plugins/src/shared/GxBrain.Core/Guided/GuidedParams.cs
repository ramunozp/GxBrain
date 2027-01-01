using System;
using GxBrain.Core.Models;

namespace GxBrain.Core.Guided
{
    /// <summary>Lectura tolerante de los parámetros de una acción del plan. Sin estado.</summary>
    public static class GuidedParams
    {
        /// <summary>Valor del parámetro sin espacios, o null si falta o está vacío.</summary>
        public static string Str(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v) || v == null) return null;
            var s = v.ToString().Trim();
            return s.Length == 0 ? null : s;
        }

        /// <summary>true si el parámetro vale true (sin distinguir mayúsculas).</summary>
        public static bool IsTrue(ToolCallEntry action, string key)
            => string.Equals(Str(action, key), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>true/false según el parámetro; null si falta o no es booleano.</summary>
        public static bool? Bool(ToolCallEntry action, string key)
        {
            var s = Str(action, key);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return null;
        }

        /// <summary>Entero del parámetro, o null si falta o no es entero.</summary>
        public static int? Int(ToolCallEntry action, string key)
            => int.TryParse(Str(action, key), out var n) ? n : (int?)null;

        /// <summary>Tipo de dato con largo y decimales: VarChar(100), Numeric(8,0). Null si no hay tipo.</summary>
        public static string TypeText(string dataType, string length, string decimals)
        {
            if (dataType == null) return null;
            if (length == null) return dataType;
            return dataType + "(" + length + (decimals != null ? "," + decimals : "") + ")";
        }
    }
}
