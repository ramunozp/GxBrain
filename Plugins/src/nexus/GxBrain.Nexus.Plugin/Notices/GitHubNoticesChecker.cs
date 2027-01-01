using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Notices
{
    public class NoticeInfo
    {
        public string Text { get; set; }
        public string Url  { get; set; }
    }

    // Chequea GitHub (repo ramunozp/GxBrain) al arrancar el coordinator: videos nuevos en el README
    // y releases nuevas. Nunca bloquea el arranque (se invoca en background) y nunca propaga
    // excepciones — sin internet o con rate-limit de GitHub, simplemente no hay avisos ese arranque.
    public class GitHubNoticesChecker
    {
        private static readonly GxLogger Log = GxLogger.For<GitHubNoticesChecker>();

        private const string RepoApiBase = "https://api.github.com/repos/ramunozp/GxBrain";
        private const string VideosUrl   = "https://www.youtube.com/@Rodo_/videos";
        private const string RepoUrl     = "https://github.com/ramunozp/GxBrain";

        // Sección del README que se cuenta — encabezado markdown seguido de líneas con links de YouTube.
        private static readonly Regex VideosSectionRx = new Regex(
            @"^##\s*Videos\s*$(?<body>.*?)(?=^##\s|\z)",
            RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        private static readonly Regex YoutubeLinkRx = new Regex(
            @"(youtube\.com/watch|youtu\.be/)", RegexOptions.IgnoreCase);

        public async Task<System.Collections.Generic.List<NoticeInfo>> CheckAsync(
            GxBrainSettings settings, Action<GxBrainSettings> onSettingsChanged)
        {
            var notices = new System.Collections.Generic.List<NoticeInfo>();
            if (settings == null) return notices;

            using (var http = new HttpClient())
            {
                http.Timeout = TimeSpan.FromSeconds(5);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("GxBrain-Plugin/1.0");
                try { System.Net.ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
                catch (Exception ex) { Log.Warn("[GitHubNoticesChecker] No se pudo forzar TLS1.2: " + ex.Message); }

                await CheckVideosAsync(http, settings, onSettingsChanged, notices);
                await CheckReleaseAsync(http, settings, onSettingsChanged, notices);
            }

            return notices;
        }

        private async Task CheckVideosAsync(HttpClient http, GxBrainSettings settings,
            Action<GxBrainSettings> onSettingsChanged, System.Collections.Generic.List<NoticeInfo> notices)
        {
            try
            {
                var resp = await http.GetAsync(RepoApiBase + "/readme");
                if (!resp.IsSuccessStatusCode)
                {
                    Log.Warn("[GitHubNoticesChecker] /readme respondió " + (int)resp.StatusCode);
                    return;
                }
                var body    = await resp.Content.ReadAsStringAsync();
                var json    = JObject.Parse(body);
                var b64     = json.Value<string>("content") ?? string.Empty;
                b64         = b64.Replace("\n", "").Replace("\r", "");
                var readme  = Encoding.UTF8.GetString(Convert.FromBase64String(b64));

                var m = VideosSectionRx.Match(readme);
                var count = 0;
                if (m.Success)
                {
                    var lines = m.Groups["body"].Value.Split('\n');
                    foreach (var line in lines)
                        if (YoutubeLinkRx.IsMatch(line)) count++;
                }

                var previous = settings.VideoCount;
                if (previous.HasValue && count > previous.Value)
                {
                    notices.Add(new NoticeInfo
                    {
                        Text = "Hay un nuevo video publicado",
                        Url  = VideosUrl
                    });
                }
                if (previous != count)
                {
                    settings.VideoCount = count;
                    onSettingsChanged?.Invoke(settings);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GitHubNoticesChecker] CheckVideosAsync falló: " + ex.Message);
            }
        }

        private async Task CheckReleaseAsync(HttpClient http, GxBrainSettings settings,
            Action<GxBrainSettings> onSettingsChanged, System.Collections.Generic.List<NoticeInfo> notices)
        {
            try
            {
                var resp = await http.GetAsync(RepoApiBase + "/releases/latest");
                if (!resp.IsSuccessStatusCode)
                {
                    // 404 es normal si el repo todavía no tiene ningún release publicado.
                    Log.Warn("[GitHubNoticesChecker] /releases/latest respondió " + (int)resp.StatusCode);
                    return;
                }
                var body    = await resp.Content.ReadAsStringAsync();
                var json    = JObject.Parse(body);
                var tag     = json.Value<string>("tag_name") ?? string.Empty;
                // Los tags se publican como "GxBrain_0.1.0.1854" (o "v0.1.0.1854"): se toma la parte numérica.
                var m = System.Text.RegularExpressions.Regex.Match(tag, @"\d+(\.\d+){1,3}");
                if (!m.Success || !Version.TryParse(m.Value, out var releaseVersion))
                {
                    Log.Warn("[GitHubNoticesChecker] tag_name no parseable como versión: '" + tag + "'.");
                    return;
                }

                var runningVersion = Assembly.GetExecutingAssembly().GetName().Version;
                if (releaseVersion > runningVersion)
                {
                    // Solo notificar si esta release es más nueva que la última ya notificada.
                    var lastNotified = settings.LastNotifiedVersion;
                    Version lastVersion;
                    if (string.IsNullOrEmpty(lastNotified) || !Version.TryParse(lastNotified, out lastVersion) ||
                        releaseVersion > lastVersion)
                    {
                        notices.Add(new NoticeInfo
                        {
                            Text = $"Hay una actualización de GxBrain ({releaseVersion})",
                            Url  = RepoUrl
                        });
                        settings.LastNotifiedVersion = releaseVersion.ToString();
                        onSettingsChanged?.Invoke(settings);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GitHubNoticesChecker] CheckReleaseAsync falló: " + ex.Message);
            }
        }
    }
}
