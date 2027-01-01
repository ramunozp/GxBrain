using System;

namespace GxBrain.Nexus.Connect
{
    /// <summary>Salida de consola con color (encabezado, éxito, error, aviso).</summary>
    public static class Ui
    {
        public static void Header(string subtitle)
        {
            Console.WriteLine();
            Console.WriteLine("  ────────────────────────────────────────────");
            Console.WriteLine("   GxBrain — " + subtitle);
            Console.WriteLine("  ────────────────────────────────────────────");
        }

        public static void Success(string text) => Colored(ConsoleColor.Green, "  ✓ " + text);
        public static void Error(string text) => Colored(ConsoleColor.Red, "  ✗ " + text);
        public static void Warn(string text) => Colored(ConsoleColor.Yellow, "  ! " + text);
        public static void Dim(string text) => Colored(ConsoleColor.DarkGray, text);

        private static void Colored(ConsoleColor color, string text)
        {
            var prev = Console.ForegroundColor;
            try { Console.ForegroundColor = color; Console.WriteLine(text); }
            finally { Console.ForegroundColor = prev; }
        }
    }
}
