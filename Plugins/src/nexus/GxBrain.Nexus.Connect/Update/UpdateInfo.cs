using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Respuesta de GET /update.</summary>
    public sealed class UpdateInfo
    {
        public string Current { get; set; }
        public string Latest { get; set; }
        public bool Available { get; set; }
        public bool Skipped { get; set; }
        public string Notes { get; set; }
        public string ReleaseUrl { get; set; }
        public UpdateAsset Asset { get; set; }
        public string PackagesDir { get; set; }
        public string GenexusExe { get; set; }
        public int? GenexusPid { get; set; }
        public string Error { get; set; }

        public static UpdateInfo From(JObject json) => json.ToObject<UpdateInfo>();
    }

    /// <summary>Archivo publicado de la versión nueva.</summary>
    public sealed class UpdateAsset
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
    }
}
