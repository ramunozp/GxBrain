using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Infrastructure;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Localiza y ejecuta d2.exe (knowledge/d2-validator/d2.exe) — binario Go standalone
    /// empaquetado DIRECTO con el plugin, sin dependencias externas (a diferencia de
    /// NodeRunner/Node.js, aquí no hace falta "instalar" nada la primera vez: el .exe ya viene
    /// listo). validate/render leen el código D2 por stdin y devuelven el resultado por
    /// stdout/stderr — sin archivos temporales.
    /// </summary>
    internal static class D2Runner
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(D2Runner));

        /// <summary>Ubica knowledge/d2-validator/d2.exe dentro del paquete instalado del plugin.</summary>
        public static string FindD2Exe()
        {
            var gxDir = GeneXusLocator.FindProgramDir();
            if (string.IsNullOrEmpty(gxDir)) return null;

            foreach (var packagesFolder in new[] { "Packages", "Addins", "ExternalObjects" })
            {
                var candidate = Path.Combine(gxDir, packagesFolder, "GxBrain", "d2-validator", "d2.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        /// <summary>
        /// Valida el código D2 intentando un RENDER real (a stdout, descartado) en vez de usar
        /// 'd2 validate' — verificado que 'd2 validate' es un chequeo más débil que el compilador
        /// real: un bloque con 'class fields cannot have children' (campo de un shape:class con
        /// hijos anidados, inválido) o una conexión que el layout engine no soporta pasaban
        /// 'validate' sin error y recién fallaban al renderizar, dejando ese diagrama sin pasar
        /// por el ciclo de reparación (bug real 2026-07-16, KB TravelAgency_GX16Course — logs
        /// mostraban 'D2Runner: render falló' para diagramas que el pipeline ya había dado por
        /// buenos). Devuelve (ok, error) — error null si ok=true. Best-effort: si el binario no
        /// está disponible o falla por cualquier motivo ajeno al propio diagrama, ok=true (no
        /// bloquea el reporte).
        /// </summary>
        public static (bool Ok, string Error) Validate(string d2Exe, string code)
        {
            var args = "- - --stdout-format svg --no-xml-tag";
            var (exitCode, _, stderr, ranOk) = Run(d2Exe, args, code, 30000);
            if (!ranOk) return (true, null);
            if (exitCode == 0) return (true, null);
            return (false, CleanError(stderr));
        }

        /// <summary>
        /// Renderiza el código D2 a SVG (sin tag XML, apto para embeber inline en HTML). salt
        /// evita colisión de IDs cuando varios diagramas van en el mismo documento. sketch=true
        /// agrega '--sketch' (estilo dibujado a mano de D2, elegido por el usuario al pedir el
        /// reporte). themeId: 0 = Neutral Default (mismo default que d2.exe) — se probó forzar
        /// 1 (Neutral Grey) global para todos los diagramas, pero afectaba a todos por igual sin
        /// resolver el problema real (revertido 2026-07-16); ahora el selector de tema del visor
        /// (ver D2Renderer.RenderThemeVariants) permite elegir por diagrama sin tocar el default.
        /// Devuelve el SVG o null si falló (best-effort).
        /// </summary>
        public static string RenderSvg(string d2Exe, string code, string salt, bool sketch = false, int themeId = 0)
        {
            var args = "- - --stdout-format svg --no-xml-tag --pad 40 --salt " + salt +
                       " --theme " + themeId +
                       (sketch ? " --sketch" : "");
            var (exitCode, stdout, stderr, ranOk) = Run(d2Exe, args, code, 60000);
            if (!ranOk || exitCode != 0)
            {
                Log.Warn($"D2Runner: render falló (salt={salt}, theme={themeId}). {stderr}");
                return null;
            }
            return stdout;
        }

        private static string CleanError(string stderr)
        {
            if (string.IsNullOrWhiteSpace(stderr)) return "error desconocido";
            // 'err: oss.terrastruct.com/d2/d2cli.validateCmd: 1:6: maps must be terminated with }'
            // — se saca el prefijo del paquete Go, queda solo la posición + mensaje.
            var idx = stderr.IndexOf("d2cli.", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return stderr.Trim();
            var afterPkg = stderr.Substring(idx);
            var colonIdx = afterPkg.IndexOf(": ", StringComparison.Ordinal);
            return colonIdx >= 0 ? afterPkg.Substring(colonIdx + 2).Trim() : afterPkg.Trim();
        }

        private static (int ExitCode, string Stdout, string Stderr, bool RanOk) Run(
            string d2Exe, string args, string stdinContent, int timeoutMs)
        {
            try
            {
                // d2.exe escribe stdout/stderr en UTF-8. Sin fijar estas dos propiedades, .NET
                // decodifica esos streams con el codepage ANSI del sistema, no UTF-8 — cualquier
                // tilde/ñ queda corrompida (bug real: "FacturaciÃ³n" en vez de "Facturación",
                // reproducido en reportes generados 2026-07-16).
                var utf8NoBomEncoding = new UTF8Encoding(false);
                var psi = new ProcessStartInfo
                {
                    FileName = d2Exe,
                    Arguments = args,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = utf8NoBomEncoding,
                    StandardErrorEncoding = utf8NoBomEncoding,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var proc = Process.Start(psi))
                {
                    var bytes = utf8NoBomEncoding.GetBytes(stdinContent ?? "");
                    proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    proc.StandardInput.BaseStream.Flush();
                    proc.StandardInput.Close();

                    var stdout = proc.StandardOutput.ReadToEnd();
                    var stderr = proc.StandardError.ReadToEnd();

                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch (Exception killEx) { Log.Warn("Kill d2.exe: " + killEx.Message); }
                        Log.Warn($"D2Runner: d2.exe excedió {timeoutMs}ms — se omite.");
                        return (-1, null, null, false);
                    }
                    return (proc.ExitCode, stdout, stderr, true);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"D2Runner: no se pudo ejecutar d2.exe. {ex.Message}");
                return (-1, null, null, false);
            }
        }
    }
}
