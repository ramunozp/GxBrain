using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>Convierte el JSON de la lista de releases en los datos del contrato. Sin red ni disco.</summary>
    public static class ReleaseParser
    {
        // Debe coincidir con per_page de GitHubReleaseFetcher.
        private const int PageSize = 30;

        private static readonly GxLogger Log = GxLogger.For<UpdateInfo>();

        private static readonly Regex TagRx = new Regex(@"^(?:GxBrain_|v)?(\d+(?:\.\d+){1,3})$", RegexOptions.IgnoreCase);
        private static readonly Regex DigestRx = new Regex(@"^sha256:([0-9a-fA-F]{64})$");

        public static UpdateInfo Parse(string json, string currentVersion, string gx)
        {
            var info = new UpdateInfo { Current = currentVersion, Gx = gx };
            try
            {
                var all = ReadArray(json);
                var releases = new List<(Version Version, string Text, JObject Json)>();
                string unknownTag = null;
                foreach (var item in all.OfType<JObject>())
                {
                    if ((bool?)item["draft"] == true || (bool?)item["prerelease"] == true) continue;
                    var tag = (string)item["tag_name"] ?? "";
                    var m = TagRx.Match(tag.Trim());
                    if (m.Success && Version.TryParse(m.Groups[1].Value, out var version))
                        releases.Add((version, m.Groups[1].Value, item));
                    else
                    {
                        Log.Warn("[Update] Etiqueta de versión no reconocida: '" + tag + "'.");
                        unknownTag = unknownTag ?? tag;
                    }
                }
                if (releases.Count == 0)
                    return unknownTag == null ? info : Fail(info, "Etiqueta de versión no reconocida: '" + unknownTag + "'.");
                if (!Version.TryParse(currentVersion, out var current))
                    return Fail(info, "Versión actual no reconocida: '" + currentVersion + "'.");

                releases = releases.OrderByDescending(r => r.Version).ToList();
                var release = releases[0].Json;
                var pending = releases.Where(r => r.Version > current).ToList();

                info.Latest = releases[0].Text;
                info.ReleaseUrl = (string)release["html_url"];
                info.Available = pending.Count > 0;
                if (!info.Available) return info;

                info.PendingVersions = pending.Count;
                info.Notes = ReleaseNotes.Build(
                    pending.Select(r => new KeyValuePair<string, JObject>(r.Text, r.Json)),
                    all.Count >= PageSize && pending.Count == releases.Count);

                var name = "GxBrain-GX" + gx + "_" + info.Latest + ".zip";
                var asset = (release["assets"] as JArray)?.OfType<JObject>()
                    .FirstOrDefault(a => string.Equals((string)a["name"], name, StringComparison.Ordinal));
                if (asset == null)
                    return Fail(info, "La versión " + info.Latest + " no trae el archivo " + name + ": instálala a mano.");
                var digest = DigestRx.Match((string)asset["digest"] ?? "");
                var url = (string)asset["browser_download_url"];
                if (!digest.Success || string.IsNullOrEmpty(url))
                    return Fail(info, "El archivo " + name + " no trae digest sha256 o enlace de descarga: instálalo a mano.");

                info.Asset = new UpdateAsset
                {
                    Name = name,
                    Url = url,
                    Size = (long?)asset["size"] ?? 0,
                    Sha256 = digest.Groups[1].Value.ToLowerInvariant()
                };
                return info;
            }
            catch (Exception ex)
            {
                Log.Warn("[Update] Respuesta de releases no válida: " + ex.Message);
                info.Latest = null;
                info.Available = false;
                info.Error = "Respuesta de GitHub no válida: " + ex.Message;
                return info;
            }
        }

        // Sin conversión de fechas: published_at se necesita como texto.
        private static JArray ReadArray(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json ?? "")) { DateParseHandling = DateParseHandling.None })
                return JArray.Load(reader);
        }

        private static UpdateInfo Fail(UpdateInfo info, string error)
        {
            Log.Warn("[Update] " + error);
            info.Error = error;
            return info;
        }
    }
}
