using System;
using System.IO;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>"update apply": espera a GeneXus, verifica el zip e instala. Corre en la copia.</summary>
    public static class UpdateApply
    {
        public static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

        public static int Run(UpdateJob job, GeneXusWaiter waiter, UpdateInstaller installer)
        {
            var closed = waiter.WaitUntilClosed(job.GenexusExe, Limit, () =>
                Console.WriteLine("  Esperando a que cierres GeneXus (guarda antes). Límite: 30 minutos..."));
            if (!closed)
            {
                Ui.Error("GeneXus siguió abierto 30 minutos. No se cambió nada. Vuelve a ejecutar: gxbrain.cmd update install");
                return 1;
            }

            var zip = UpdateValidator.ReadVerified(job.ZipPath, job.Size, job.Sha256);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var source = Path.Combine(job.UpdatesDir, job.NewVersion, "contenido-" + Guid.NewGuid().ToString("N"));
            var files = UpdateExtractor.Extract(zip, source);
            var backup = Path.Combine(job.UpdatesDir, $"respaldo-{job.CurrentVersion}-{stamp}");

            Console.WriteLine($"  Instalando {job.NewVersion} en {job.PackagesDir}...");
            var result = installer.Install(source, files, job.PackagesDir, backup);
            if (!result.Installed)
            {
                Ui.Error("No se pudo instalar: " + result.Error);
                if (result.RestoreErrors.Count == 0)
                    Ui.Warn($"Quedó la versión anterior ({job.CurrentVersion}).");
                else
                {
                    Ui.Error("LA RESTAURACIÓN FALLÓ: Packages puede tener archivos de las dos versiones.");
                    foreach (var e in result.RestoreErrors) Ui.Error(e);
                    Ui.Error("Copia a mano los archivos del respaldo: " + backup);
                }
                return 1;
            }

            Ui.Success($"GxBrain {job.NewVersion} instalado. Respaldo de la anterior: {backup}");
            Console.WriteLine();
            Console.WriteLine("  Pasos que faltan:");
            Console.WriteLine($"   1. Ejecuta: \"{job.GenexusExe}\" /install");
            Console.WriteLine("   2. Abre la KB.");
            Console.WriteLine("   3. Sal de Claude y vuelve a entrar.");
            return 0;
        }
    }
}
