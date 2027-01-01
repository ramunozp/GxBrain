using System;
using System.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Distingue los errores que pueden resolverse solos al repetir la acción (bloqueos, tiempos de espera,
    /// conexión) de los deterministas (validación, regla, "no existe", "ya existe"), que no se reintentan.
    /// </summary>
    internal static class TransientError
    {
        private static readonly string[] Markers =
        {
            "timeout", "timed out", "tiempo de espera", "deadlock", "interbloqueo",
            "connection", "conexión", "transport-level", "network-related",
            "being used by another process", "siendo utilizado en otro proceso",
            "collection was modified", "se ha modificado la colección"
        };

        public static bool IsTransient(string error)
            => !string.IsNullOrEmpty(error)
               && Markers.Any(m => error.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
