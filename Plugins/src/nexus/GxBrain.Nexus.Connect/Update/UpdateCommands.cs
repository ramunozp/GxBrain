using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Comandos "update [check|install|skip|apply]".</summary>
    public static class UpdateCommands
    {
        private const string ExeName = "GxBrain.Connect.exe";

        public static int Run(string[] args)
        {
            var sub = args.Length > 1 ? args[1].ToLowerInvariant() : "check";
            if (sub == "apply") return Apply(args.Length > 2 ? args[2] : null);
            if (sub != "check" && sub != "install" && sub != "skip")
            {
                Ui.Error("Uso: gxbrain.cmd update [check | install | skip]");
                return 1;
            }

            try
            {
                Ui.Header("Actualización");
                var port = PortLocator.ReadPort(PortLocator.FindPortFile(Environment.CurrentDirectory));
                if (port == null)
                {
                    Ui.Error("No se encontró GxBrain para esta carpeta. Ejecuta el comando desde la carpeta Web de la KB con GeneXus abierto.");
                    return 1;
                }
                var api = new GxBrainApi(port);
                var response = api.Get("/update");
                if (!response.Ok) { Ui.Error(response.Message); return 1; }
                var info = UpdateInfo.From(response.Body);

                if (sub == "skip") return Skip(api, info);
                return sub == "install" ? Install(info) : Check(info);
            }
            catch (Exception ex)
            {
                Ui.Error("Falló la actualización: " + ex.Message);
                return 1;
            }
        }

        private static int Check(UpdateInfo info)
        {
            Console.WriteLine($"  Versión actual: {info.Current}");
            if (info.Latest == null && info.Error != null) { Ui.Error(info.Error); return 1; }
            if (!info.Available) { Ui.Success("No hay una versión nueva."); return 0; }

            Console.WriteLine($"  Versión nueva:  {info.Latest}" + (info.Skipped ? "  (marcada para no preguntar)" : ""));
            if (!string.IsNullOrWhiteSpace(info.Notes))
            {
                Console.WriteLine();
                Console.WriteLine("  Novedades:");
                Console.WriteLine(info.Notes);
            }
            Console.WriteLine();
            if (info.Asset == null)
            {
                Ui.Warn(info.Error ?? "No hay archivo para este GeneXus.");
                Console.WriteLine($"  Se instala a mano desde: {info.ReleaseUrl}");
            }
            else
            {
                Console.WriteLine("  Para instalarla:     gxbrain.cmd update install");
                Console.WriteLine("  Para no preguntar:   gxbrain.cmd update skip");
            }
            return 0;
        }

        private static int Skip(GxBrainApi api, UpdateInfo info)
        {
            if (!info.Available || info.Latest == null)
            {
                Ui.Error(info.Error ?? "No hay una versión nueva que omitir.");
                return 1;
            }
            var response = api.Post("/update", new JObject { ["skip"] = info.Latest });
            if (!response.Ok) { Ui.Error(response.Message); return 1; }
            Ui.Success($"No se volverá a preguntar por la versión {info.Latest}.");
            return 0;
        }

        private static int Install(UpdateInfo info)
        {
            var reason = !info.Available ? info.Error ?? "No hay una versión nueva."
                : info.Asset == null ? info.Error ?? "No hay archivo para este GeneXus."
                : UpdateValidator.Check(info.Latest, info.Asset);
            if (reason == null && (string.IsNullOrWhiteSpace(info.PackagesDir) || !Directory.Exists(info.PackagesDir)
                                   || string.IsNullOrWhiteSpace(info.GenexusExe)))
                reason = "GxBrain no informó una carpeta Packages y un ejecutable de GeneXus válidos.";
            if (reason != null)
            {
                Ui.Error(reason);
                if (!string.IsNullOrWhiteSpace(info.ReleaseUrl)) Console.WriteLine($"  Descarga manual: {info.ReleaseUrl}");
                return 1;
            }

            var updatesDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GxBrain", "updates");
            var versionDir = Path.Combine(updatesDir, info.Latest);
            Directory.CreateDirectory(versionDir);
            var zipPath = Path.Combine(versionDir, info.Asset.Name);

            Console.WriteLine($"  Descargando {info.Asset.Name}...");
            try
            {
                UpdateDownloader.Download(info.Asset.Url, zipPath, info.Asset.Size);
                var zip = UpdateValidator.ReadVerified(zipPath, info.Asset.Size, info.Asset.Sha256);
                // Se extrae ya para rechazar un zip malo antes de pedir que se cierre GeneXus.
                UpdateExtractor.Extract(zip, Path.Combine(versionDir, "contenido-" + Guid.NewGuid().ToString("N")));
            }
            catch (Exception ex)
            {
                Ui.Error("Descarga rechazada: " + ex.Message);
                try { File.Delete(zipPath); }
                catch (Exception del) { Ui.Warn($"No se pudo borrar {zipPath}: {del.Message}"); }
                return 1;
            }

            // El exe instalado se va a reemplazar: la instalación la hace una copia.
            var ownDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var name in new[] { ExeName, ExeName + ".config", "Newtonsoft.Json.dll" })
                File.Copy(Path.Combine(ownDir, name), Path.Combine(versionDir, name), true);

            var jobPath = Path.Combine(versionDir, "trabajo.json");
            new UpdateJob
            {
                CurrentVersion = SafeName(info.Current), NewVersion = info.Latest,
                ZipPath = zipPath, Size = info.Asset.Size, Sha256 = info.Asset.Sha256,
                PackagesDir = info.PackagesDir, GenexusExe = info.GenexusExe, GenexusPid = info.GenexusPid,
                GenexusImagePath = info.GenexusPid == null ? null : ProcessQuery.ImagePath(info.GenexusPid.Value),
                UpdatesDir = updatesDir
            }.Save(jobPath);

            var start = new ProcessStartInfo(Path.Combine(versionDir, ExeName), $"update apply \"{jobPath}\"")
            {
                UseShellExecute = true,   // ventana propia
                WorkingDirectory = versionDir
            };
            if (!CanWrite(info.PackagesDir)) start.Verb = "runas";
            try { using (Process.Start(start)) { } }
            catch (Win32Exception ex)
            {
                Ui.Error("No se pudo abrir la ventana de instalación (¿se rechazó el permiso de administrador?): " + ex.Message);
                return 1;
            }

            Ui.Success("Descarga verificada. Guarda y cierra GeneXus: la ventana de GxBrain instalará sola.");
            return 0;
        }

        private static string SafeName(string version) =>
            string.Join("_", (version ?? "desconocida").Split(Path.GetInvalidFileNameChars()));

        private static bool CanWrite(string packagesDir)
        {
            foreach (var dir in new[] { packagesDir, Path.Combine(packagesDir, "GxBrain") })
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    var probe = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
                    using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                }
                catch (UnauthorizedAccessException ex)
                {
                    Ui.Dim($"  Se pedirá permiso de administrador: {ex.Message}");
                    return false;
                }
            }
            return true;
        }

        private static int Apply(string jobPath)
        {
            int code = 1;
            try
            {
                Ui.Header("Instalación de la actualización");
                if (jobPath == null) { Ui.Error("Falta el archivo de trabajo."); return 1; }
                var job = UpdateJob.Load(jobPath);
                var waiter = new GeneXusWaiter(() => ProcessQuery.Find(job.GenexusExe, job.GenexusPid, job.GenexusImagePath),
                                               () => DateTime.UtcNow, Thread.Sleep);
                code = UpdateApply.Run(job, waiter, new UpdateInstaller());
            }
            catch (Exception ex)
            {
                Ui.Error("No se instaló nada: " + ex.Message);
            }
            finally
            {
                Console.WriteLine();
                Console.WriteLine("  Pulsa una tecla para cerrar...");
                try { Console.ReadKey(true); }
                catch (InvalidOperationException ex) { Ui.Dim("  " + ex.Message); }
            }
            return code;
        }
    }
}
