using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>Descarga en una sola llamada el JSON de las últimas versiones publicadas (límite de 5 s). Lanza si falla.</summary>
    public static class GitHubReleaseFetcher
    {
        private static readonly GxLogger Log = GxLogger.For<UpdateService>();
        private const string ReleasesUrl = "https://api.github.com/repos/ramunozp/GxBrain/releases?per_page=30";

        public static async Task<string> FetchLatestAsync()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch (Exception ex) { Log.Warn("[Update] No se pudo forzar TLS1.2: " + ex.Message); }

            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("GxBrain-Plugin/1.0");
                return await http.GetStringAsync(ReleasesUrl).ConfigureAwait(false);
            }
        }
    }
}
