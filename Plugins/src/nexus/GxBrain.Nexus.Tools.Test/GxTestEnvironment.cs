using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;

[assembly: Parallelizable(ParallelScope.None)]

namespace GxBrain.Nexus.Tools.Test
{
    // Entorno compartido para todos los tests.
    // Registra el AssemblyResolve hook la primera vez que se referencia esta clase,
    // permitiendo instanciar tipos de GxBrain.Nexus.Tools que dependen de Artech DLLs.
    internal static class GxTestEnvironment
    {
        internal static readonly string GxDir;
        internal static readonly bool IsAvailable;

        static GxTestEnvironment()
        {
#if GX16
            // Build GX16 (Run-Tests.ps1 -Gx 16): las DLL de Artech se cargan de la instalación de GeneXus 16.
            GxDir = Environment.GetEnvironmentVariable("GX16_PROGRAM_DIR") ?? @"C:\GeneXus\16";
#else
            GxDir = Environment.GetEnvironmentVariable("GX_PROGRAM_DIR")
                 ?? Environment.GetEnvironmentVariable("GeneXusDir")
                 ?? @"C:\GeneXus\18";
#endif
            IsAvailable = Directory.Exists(GxDir);
            if (IsAvailable)
                AppDomain.CurrentDomain.AssemblyResolve += ResolveArtech;
        }

        private static Assembly ResolveArtech(object sender, ResolveEventArgs args)
        {
            try
            {
                var name = new AssemblyName(args.Name).Name;
                var path = Path.Combine(GxDir, name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
