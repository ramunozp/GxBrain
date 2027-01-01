using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Resultado de copiar la versión nueva sobre Packages.</summary>
    public sealed class InstallResult
    {
        public bool Installed { get; set; }
        public string Error { get; set; }
        /// <summary>Archivos que no se pudieron dejar como estaban (vacío si la restauración fue completa).</summary>
        public List<string> RestoreErrors { get; } = new List<string>();
    }

    /// <summary>Respalda, copia y, ante cualquier fallo, restaura. No borra archivos que no estén en el zip.</summary>
    public sealed class UpdateInstaller
    {
        private readonly Action<string, string> _copy;

        /// <param name="copy">Copia origen→destino pisando; se reemplaza en las pruebas para provocar fallos.</param>
        public UpdateInstaller(Action<string, string> copy = null)
        {
            _copy = copy ?? ((from, to) => File.Copy(from, to, true));
        }

        public InstallResult Install(string sourceDir, IEnumerable<string> files, string targetDir, string backupDir)
        {
            var result = new InstallResult();
            var list = files.ToList();
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var touched = new List<string>();
            var createdDirs = new List<string>();
            try
            {
                // 1. Respaldo completo antes de tocar nada.
                Directory.CreateDirectory(backupDir);
                foreach (var file in list)
                {
                    var target = Path.Combine(targetDir, file);
                    if (!File.Exists(target)) continue;
                    var backup = Path.Combine(backupDir, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup));
                    File.Copy(target, backup, false);
                    existing.Add(file);
                }
                File.WriteAllLines(Path.Combine(backupDir, "archivos-nuevos.txt"), list.Where(f => !existing.Contains(f)).ToArray());

                // 2. Copia.
                foreach (var file in list)
                {
                    var target = Path.Combine(targetDir, file);
                    CreateDirs(Path.GetDirectoryName(target), createdDirs);
                    touched.Add(file);
                    _copy(Path.Combine(sourceDir, file), target);
                }
                result.Installed = true;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                Restore(touched, existing, createdDirs, targetDir, backupDir, result);
            }
            return result;
        }

        private static void Restore(List<string> touched, HashSet<string> existing, List<string> createdDirs,
                                    string targetDir, string backupDir, InstallResult result)
        {
            foreach (var file in touched)
            {
                var target = Path.Combine(targetDir, file);
                try
                {
                    if (!existing.Contains(file)) File.Delete(target);
                    else if (!SameContent(target, Path.Combine(backupDir, file)))
                        File.Copy(Path.Combine(backupDir, file), target, true);
                }
                catch (Exception ex) { result.RestoreErrors.Add($"{target}: {ex.Message}"); }
            }
            for (int i = createdDirs.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (Directory.Exists(createdDirs[i]) && !Directory.EnumerateFileSystemEntries(createdDirs[i]).Any())
                        Directory.Delete(createdDirs[i]);
                }
                catch (Exception ex) { result.RestoreErrors.Add($"{createdDirs[i]}: {ex.Message}"); }
            }
        }

        // El archivo que falló puede estar intacto y bloqueado: si es igual al respaldo no hay que reescribirlo.
        private static bool SameContent(string a, string b)
        {
            if (!File.Exists(a)) return false;
            try
            {
                using (var stream = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var copy = new MemoryStream())
                {
                    stream.CopyTo(copy);
                    return copy.ToArray().SequenceEqual(File.ReadAllBytes(b));
                }
            }
            catch (IOException ex)
            {
                Ui.Warn($"No se pudo comparar {a}: {ex.Message}");
                return false;
            }
        }

        // Crea las carpetas que falten y las anota (de la más alta a la más baja) para quitarlas si hay que restaurar.
        private static void CreateDirs(string dir, List<string> created)
        {
            var missing = new Stack<string>();
            for (var d = dir; !string.IsNullOrEmpty(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d))
                missing.Push(d);
            foreach (var d in missing)
            {
                Directory.CreateDirectory(d);
                created.Add(d);
            }
        }
    }
}
