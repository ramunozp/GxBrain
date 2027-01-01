using System;

namespace GxBrain.Core.Formatting
{
    /// <summary>
    /// Bloque de texto que GxBrain mantiene dentro de un archivo que también puede editar el usuario (CLAUDE.md,
    /// AGENTS.md): solo se reemplaza lo que está entre las marcas; el resto del archivo no se toca.
    /// </summary>
    public static class ManagedBlock
    {
        public const string Start = "<!-- GxBrain:inicio (bloque mantenido por GxBrain; no editar) -->";
        public const string End   = "<!-- GxBrain:fin -->";

        /// <summary>Devuelve el contenido del archivo con el bloque de GxBrain puesto o actualizado.</summary>
        public static string Upsert(string existing, string blockBody)
        {
            var block = Start + "\n" + (blockBody ?? string.Empty).Trim() + "\n" + End;
            if (string.IsNullOrEmpty(existing)) return block + "\n";
            var s = existing.IndexOf(Start, StringComparison.Ordinal);
            var e = s < 0 ? -1 : existing.IndexOf(End, s, StringComparison.Ordinal);
            if (s >= 0 && e > s)
                return existing.Substring(0, s) + block + existing.Substring(e + End.Length);
            return existing.TrimEnd() + "\n\n" + block + "\n";
        }
    }
}
