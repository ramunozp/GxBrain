using System;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Marcas (en la Description) que el importador deja en sus objetos; cleanup_design solo borra los
    /// que las tienen, nunca por nombre solamente.
    /// </summary>
    public static class ImporterMarkers
    {
        public const string HomeDescription = "Home/Dashboard generada por GxBrain";
        public const string DsoDescriptionPrefix = "DSO importado:";

        public static bool IsImportedHome(string name, string description) =>
            name != null && name.EndsWith("_Home", StringComparison.OrdinalIgnoreCase)
            && string.Equals(description, HomeDescription, StringComparison.Ordinal);

        public static bool IsImportedDso(string name, string description) =>
            name != null && name.StartsWith("DSO_", StringComparison.OrdinalIgnoreCase)
            && description != null && description.StartsWith(DsoDescriptionPrefix, StringComparison.Ordinal);
    }
}
