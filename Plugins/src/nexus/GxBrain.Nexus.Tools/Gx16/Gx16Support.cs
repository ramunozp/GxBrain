#if GX16
namespace GxBrain.Nexus.Tools.Gx16
{
    /// <summary>Mensajes de las funciones que no existen en el SDK de GeneXus 16.</summary>
    public static class Gx16Support
    {
        public const string ApiObjectsUnavailable = "Los objetos API no existen en GeneXus 16.";
        public const string DesignSystemUnavailable = "El Design System (DSO) no existe en GeneXus 16.";
        public const string MasterPageUnavailable =
            "La master page de GxBrain usa el Design System Unanimo, que no existe en GeneXus 16.";
        public const string UrlRewriteUnavailable = "URL Rewrite no existe en GeneXus 16.";
        public const string OnlyStructureUnavailable =
            "onlyStructure no está disponible en GeneXus 16. Vuelve a exportar sin ese parámetro.";
    }
}
#endif
