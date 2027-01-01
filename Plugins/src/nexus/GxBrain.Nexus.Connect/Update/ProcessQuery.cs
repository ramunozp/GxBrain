using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Procesos del sistema que pueden ser GeneXus: por nombre del ejecutable y por PID conocido.</summary>
    public static class ProcessQuery
    {
        public static List<ProcessEntry> Find(string genexusExe, int? genexusPid, string genexusImagePath)
        {
            var name = Path.GetFileNameWithoutExtension(genexusExe);
            var result = new List<ProcessEntry>();
            foreach (var process in Process.GetProcessesByName(name))
                using (process) result.Add(Describe(process.Id, ImagePath(process.Id), genexusExe, genexusPid, genexusImagePath));

            if (genexusPid != null && !result.Exists(p => p.Id == genexusPid))
            {
                try
                {
                    using (var process = Process.GetProcessById(genexusPid.Value))
                        // El PID pudo reutilizarse en otro programa: solo cuenta si conserva el nombre.
                        if (string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase))
                            result.Add(Describe(process.Id, ImagePath(process.Id), genexusExe, genexusPid, genexusImagePath));
                }
                catch (ArgumentException) { /* ya no existe ese proceso: es lo esperado al cerrar GeneXus */ }
                catch (InvalidOperationException ex) { Ui.Dim($"  El proceso {genexusPid} terminó: {ex.Message}"); }
            }
            return result;
        }

        // Path null (no se pudo leer): cuenta como abierto. No se avisa aquí: se consulta cada 2 segundos.
        // El GeneXus que pidió la actualización se reconoce por PID, y otro abierto después, por la ruta que
        // informa Windows: comparar solo con genexusExe lo daría por cerrado en unidades de red, subst o enlaces.
        public static ProcessEntry Describe(int pid, string imagePath, string genexusExe, int? genexusPid, string genexusImagePath)
        {
            bool same = pid == genexusPid || (imagePath != null
                && string.Equals(imagePath, genexusImagePath, StringComparison.OrdinalIgnoreCase));
            return new ProcessEntry { Id = pid, Path = same ? genexusExe : imagePath };
        }

        // Process.MainModule falla si GeneXus corre como administrador y esta ventana no; con el permiso
        // limitado de consulta Windows sí entrega la ruta.
        public static string ImagePath(int pid)
        {
            var handle = OpenProcess(QueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var buffer = new StringBuilder(32768);
                int size = buffer.Capacity;
                return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
            }
            finally { CloseHandle(handle); }
        }

        private const int QueryLimitedInformation = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
