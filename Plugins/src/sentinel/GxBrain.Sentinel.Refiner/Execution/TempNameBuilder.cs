using System;

namespace GxBrain.Sentinel.Execution
{
    /// <summary>
    /// Arma el nombre del objeto/atributo TEMPORAL del DryRun. Lógica pura (sin SDK, sin estado).
    ///
    /// Esquema:
    ///  - Si "GxBTmp_" + nombre cabe en el límite de la KB → "GxBTmp_" + nombre (igual que siempre).
    ///  - Si no cabe → "GxBTmp_" + nombre truncado + hash de 6 caracteres base36 (mayúsculas) del
    ///    nombre COMPLETO, de modo que el largo total sea exactamente el límite. El hash es
    ///    determinista (mismo nombre → mismo temporal: sirve para el lock por nombre y la limpieza de
    ///    residuales de corridas previas) y distingue nombres que se truncan igual.
    /// El prefijo "GxBTmp_" se conserva siempre: la limpieza de huérfanos del coordinador lo busca por prefijo.
    /// </summary>
    public static class TempNameBuilder
    {
        public const string Prefix = "GxBTmp_";
        private const int HashLength = 6;
        private const string Base36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

        /// <param name="realName">Nombre real del objeto/atributo.</param>
        /// <param name="maxLength">Límite de la KB (SignificantXNameLength) para ese tipo de nombre.</param>
        /// <param name="reservedSuffix">Caracteres que GeneXus/GxBrain agregan después (ej. "Id" de la
        /// Transaction → 2): el nombre temporal deja ese margen.</param>
        public static string Build(string realName, int maxLength, int reservedSuffix = 0)
        {
            if (string.IsNullOrEmpty(realName)) return Prefix + realName;

            int effective = Math.Max(Prefix.Length + 1, maxLength - Math.Max(0, reservedSuffix));
            if (Prefix.Length + realName.Length <= effective)
                return Prefix + realName;

            int room = effective - Prefix.Length;                 // >= 1
            int hashLen = Math.Min(HashLength, room);
            int keep = room - hashLen;
            return Prefix + realName.Substring(0, Math.Min(keep, realName.Length)) + Hash(realName, hashLen);
        }

        /// <summary>True si el nombre ya tiene la forma de un temporal de DryRun (empieza con el prefijo).</summary>
        public static bool IsTempName(string name) =>
            !string.IsNullOrEmpty(name) && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

        // FNV-1a de 32 bits sobre el nombre en mayúsculas (GeneXus no distingue mayúsculas) → base36.
        private static string Hash(string name, int length)
        {
            uint h = 2166136261;
            foreach (var c in name.ToUpperInvariant())
            {
                h ^= c;
                h *= 16777619;
            }
            var chars = new char[length];
            ulong v = h;
            for (int i = length - 1; i >= 0; i--)
            {
                chars[i] = Base36[(int)(v % 36)];
                v /= 36;
            }
            return new string(chars);
        }
    }
}
