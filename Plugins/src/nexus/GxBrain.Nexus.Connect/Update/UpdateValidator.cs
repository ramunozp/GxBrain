using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Comprobaciones del origen y del contenido de la descarga.</summary>
    public static class UpdateValidator
    {
        public const string DownloadPrefix = "https://github.com/ramunozp/GxBrain/releases/download/";

        /// <summary>Motivo del rechazo, o null si versión, nombre, URL, tamaño y hash son aceptables.</summary>
        public static string Check(string version, UpdateAsset asset)
        {
            if (!Regex.IsMatch(version ?? "", @"\A[0-9]+(\.[0-9]+){1,3}\z"))
                return $"La versión nueva no es válida: '{version}'.";
            if (asset == null) return "No hay archivo de descarga para este GeneXus.";
            if (!Regex.IsMatch(asset.Name ?? "", @"\A[A-Za-z0-9_\-.]+\.zip\z"))
                return $"El nombre del archivo no es válido: '{asset.Name}'.";
            if (!IsAllowedUrl(asset.Url))
                return $"La URL de descarga no es del repositorio de GxBrain: '{asset.Url}'.";
            if (!Regex.IsMatch(asset.Sha256 ?? "", @"\A[0-9a-fA-F]{64}\z"))
                return "La versión publicada no trae un SHA-256 válido.";
            if (asset.Size <= 0) return "La versión publicada no indica el tamaño del archivo.";
            return null;
        }

        // Se compara también la forma normalizada: un ".." no puede salir del repositorio.
        public static bool IsAllowedUrl(string url) =>
            url != null
            && url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.AbsoluteUri.StartsWith(DownloadPrefix, StringComparison.Ordinal);

        public static string Sha256Of(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Lee el archivo una sola vez y lo devuelve solo si tamaño y SHA-256 coinciden.</summary>
        public static byte[] ReadVerified(string path, long size, string sha256)
        {
            var length = new FileInfo(path).Length;
            if (length != size)
                throw new InvalidDataException($"El tamaño no coincide: se esperaban {size} bytes y hay {length}.");
            var data = File.ReadAllBytes(path);
            if (!string.Equals(Sha256Of(data), sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El SHA-256 no coincide con el publicado.");
            return data;
        }
    }
}
