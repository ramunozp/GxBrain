namespace GxBrain.Core.Guided
{
    /// <summary>Nombre con el que GeneXus muestra una propiedad (verificado en Artech.Genexus.Common GX16 y GX18).</summary>
    public static class GuidedPropertyNames
    {
        // Si no hay nombre visible, se devuelve el interno.
        public static string Display(string internalName)
        {
            if (string.Equals(internalName, "idISBUSINESSCOMPONENT", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(internalName, "BusinessComponent", System.StringComparison.OrdinalIgnoreCase))
                return "Business Component";
            switch (internalName ?? "")
            {
                case "HORIZONTAL_DESCRIPTION": return "Title";
                case "VERTICAL_DESCRIPTION": return "Column title";
                default: return internalName ?? "";
            }
        }
    }
}
