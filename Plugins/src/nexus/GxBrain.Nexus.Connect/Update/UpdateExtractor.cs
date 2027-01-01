using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Extrae el zip de una versión rechazando cualquier entrada ajena al plugin.</summary>
    public static class UpdateExtractor
    {
        private const string Dll = "GxBrain.dll";
        private const string Package = "GxBrain.package";
        private const string Folder = "GxBrain/";

        /// <summary>
        /// Extrae en <paramref name="targetDir"/> (carpeta nueva) y devuelve las rutas relativas de los archivos.
        /// Primero valida todas las entradas: si una se rechaza no se escribe nada.
        /// </summary>
        public static List<string> Extract(byte[] zip, string targetDir)
        {
            if (Directory.Exists(targetDir))
                throw new IOException("La carpeta de extracción ya existe: " + targetDir);

            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                var files = new List<KeyValuePair<string, ZipArchiveEntry>>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    var isFolder = name.EndsWith("/", StringComparison.Ordinal);
                    Validate(entry.FullName, isFolder ? name.Substring(0, name.Length - 1) : name, isFolder);
                    if (isFolder) continue;
                    if (!seen.Add(name)) throw new InvalidDataException("Entrada repetida en el zip: " + entry.FullName);
                    files.Add(new KeyValuePair<string, ZipArchiveEntry>(name.Replace('/', Path.DirectorySeparatorChar), entry));
                }
                if (!seen.Contains(Dll) || !seen.Contains(Package))
                    throw new InvalidDataException($"El zip no contiene {Dll} y {Package}.");

                Directory.CreateDirectory(targetDir);
                var result = new List<string>();
                foreach (var file in files)
                {
                    var path = Path.Combine(targetDir, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var source = file.Value.Open())
                    using (var dest = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        source.CopyTo(dest);
                    result.Add(file.Key);
                }
                return result;
            }
        }

        private static void Validate(string original, string name, bool isFolder)
        {
            var parts = name.Split('/');
            foreach (var part in parts)
            {
                // Windows descarta puntos y espacios finales: ".. " también subiría de carpeta.
                if (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal)
                    || part.IndexOf(':') >= 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Ruta no permitida en el zip: " + original);
            }

            bool allowed = name.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)
                || (isFolder && string.Equals(name, "GxBrain", StringComparison.OrdinalIgnoreCase))
                || (!isFolder && (string.Equals(name, Dll, StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(name, Package, StringComparison.OrdinalIgnoreCase)));
            if (!allowed) throw new InvalidDataException("El zip trae una entrada ajena a GxBrain: " + original);
        }
    }
}
