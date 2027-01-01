using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Archivo de trabajo que "update install" deja a la copia que ejecuta "update apply".</summary>
    public sealed class UpdateJob
    {
        public string CurrentVersion { get; set; }
        public string NewVersion { get; set; }
        public string ZipPath { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
        public string PackagesDir { get; set; }
        public string GenexusExe { get; set; }
        public int? GenexusPid { get; set; }
        // Ruta del mismo ejecutable según Windows: difiere de GenexusExe si está en una unidad de red, subst o enlace.
        public string GenexusImagePath { get; set; }
        // Carpeta de actualizaciones del usuario original (al elevar, %LOCALAPPDATA% puede ser otro).
        public string UpdatesDir { get; set; }

        public void Save(string path) => File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented), Encoding.UTF8);

        public static UpdateJob Load(string path) => JsonConvert.DeserializeObject<UpdateJob>(File.ReadAllText(path, Encoding.UTF8));
    }
}
