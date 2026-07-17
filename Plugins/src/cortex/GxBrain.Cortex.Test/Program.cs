using System.Reflection;
using NUnitLite;

namespace GxBrain.Cortex.Test
{
    /// <summary>
    /// Runner híbrido (NUnitLite). Corre los tests del assembly en net48 x86 sin el adapter de VSTest.
    /// - CLI: ejecutar el .exe generado.
    /// - Dentro de GeneXus: invocar <c>new AutoRun(typeof(Program).Assembly).Execute(args, writer, reader)</c>.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
            => new AutoRun(Assembly.GetExecutingAssembly()).Execute(args);
    }
}
