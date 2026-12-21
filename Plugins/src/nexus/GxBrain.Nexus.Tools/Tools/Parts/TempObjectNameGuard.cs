using System;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Valida que un nombre de objeto sea un temporal de validación (prefijo GxBTmp_).</summary>
    public static class TempObjectNameGuard
    {
        // Duplicado a propósito de DryRunEngine.TempPrefix / KbToolBase.DryRunTempPrefix / TempNameBuilder.Prefix.
        public const string Prefix = "GxBTmp_";

        public static bool IsTempName(string name) =>
            !string.IsNullOrWhiteSpace(name)
            && name.Length > Prefix.Length
            && name.StartsWith(Prefix, StringComparison.Ordinal);
    }
}
