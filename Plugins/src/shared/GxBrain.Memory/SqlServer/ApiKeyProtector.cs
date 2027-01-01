using System;
using System.Security.Cryptography;
using System.Text;

namespace GxBrain.Memory.SqlServer
{
    /// <summary>
    /// Cifra las API keys que se guardan en gb.GxBrain_Settings con DPAPI (cuenta de Windows actual): quien lea la
    /// base no obtiene la clave. Un valor cifrado por otro usuario u otro equipo no se puede descifrar.
    /// Los valores sin prefijo son de versiones anteriores, que guardaban texto plano.
    /// </summary>
    public static class ApiKeyProtector
    {
        public const string Prefix = "dpapi:";

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GxBrain.ApiKey.v1");

        public static bool IsProtected(string stored)
            => stored != null && stored.StartsWith(Prefix, StringComparison.Ordinal);

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return string.Empty;
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(bytes);
        }

        /// <summary>Devuelve la clave en claro. Lanza <see cref="CryptographicException"/> si la cifró otro usuario o
        /// equipo, y <see cref="FormatException"/> si el valor está dañado.</summary>
        public static string Unprotect(string stored)
        {
            if (!IsProtected(stored)) return stored;
            var bytes = Convert.FromBase64String(stored.Substring(Prefix.Length));
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser));
        }
    }
}
