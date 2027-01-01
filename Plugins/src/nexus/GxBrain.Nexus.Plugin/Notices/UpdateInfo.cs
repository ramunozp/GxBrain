using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>Archivo de la versión publicada que corresponde a este GeneXus.</summary>
    public sealed class UpdateAsset
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
        [JsonProperty("sha256")] public string Sha256 { get; set; }
    }

    /// <summary>Respuesta de GET /update (agentes/interno/contrato-actualizacion.md).</summary>
    public sealed class UpdateInfo
    {
        [JsonProperty("current")] public string Current { get; set; }
        [JsonProperty("latest")] public string Latest { get; set; }
        [JsonProperty("available")] public bool Available { get; set; }
        [JsonProperty("skipped")] public bool Skipped { get; set; }
        [JsonProperty("gx")] public string Gx { get; set; }
        [JsonProperty("notes")] public string Notes { get; set; }
        [JsonProperty("releaseUrl")] public string ReleaseUrl { get; set; }
        [JsonProperty("asset")] public UpdateAsset Asset { get; set; }
        [JsonProperty("packagesDir")] public string PackagesDir { get; set; }
        [JsonProperty("genexusExe")] public string GenexusExe { get; set; }
        [JsonProperty("genexusPid")] public int GenexusPid { get; set; }
        [JsonProperty("error")] public string Error { get; set; }

        /// <summary>Cantidad de versiones posteriores a la actual. No es parte del contrato.</summary>
        [JsonIgnore] public int PendingVersions { get; set; }

        public UpdateInfo Copy() => (UpdateInfo)MemberwiseClone();
    }
}
