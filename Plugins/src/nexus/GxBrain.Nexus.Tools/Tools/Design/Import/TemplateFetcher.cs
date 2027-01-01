using System;
using GxBrain.Logging;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>Resultado de bajar una plantilla: HTML + CSS concatenado (linkeados + inline).</summary>
    public class FetchedTemplate
    {
        public string Html { get; set; } = "";
        public string Css { get; set; } = "";
        public List<string> CssUrls { get; set; } = new List<string>();
    }

    /// <summary>
    /// Baja una plantilla web: el HTML y sus stylesheets (link rel=stylesheet + &lt;style&gt; inline).
    /// Sync (WebClient) con TLS 1.2 y User-Agent (sitios bloquean sin UA). Acota cantidad/tamaño.
    /// </summary>
    public static class TemplateFetcher
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(TemplateFetcher));

        private const int MaxStylesheets = 8;
        private const int MaxCssBytes = 2_000_000;

        public static FetchedTemplate Fetch(string url)
        {
            // .NET 4.8 default puede no incluir TLS 1.2 → habilitarlo para HTTPS.
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

            var result = new FetchedTemplate();
            result.Html = Download(url);

            var baseUri = new Uri(url);
            var css = new StringBuilder();

            // <style> inline
            foreach (Match m in Regex.Matches(result.Html, "<style[^>]*>(.*?)</style>",
                         RegexOptions.Singleline | RegexOptions.IgnoreCase))
                css.AppendLine(m.Groups[1].Value);

            // <link rel="stylesheet" href="...">
            int count = 0;
            foreach (Match m in Regex.Matches(result.Html, "<link[^>]+>", RegexOptions.IgnoreCase))
            {
                var tag = m.Value;
                if (tag.IndexOf("stylesheet", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var href = Attr(tag, "href");
                if (string.IsNullOrWhiteSpace(href)) continue;
                if (count++ >= MaxStylesheets) break;
                try
                {
                    var abs = new Uri(baseUri, href).ToString();
                    result.CssUrls.Add(abs);
                    css.AppendLine(Download(abs));
                    if (css.Length > MaxCssBytes) break;
                }
                catch (Exception ex) { Log.Warn($"[Template] No se pudo descargar la hoja de estilo '{href}'; se sigue sin ella: {ex.Message}"); }
            }

            result.Css = css.ToString();
            return result;
        }

        private static string Download(string url)
        {
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.UserAgent] =
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) GxBrain/1.0";
                wc.Headers[HttpRequestHeader.Accept] = "text/html,text/css,*/*";
                return wc.DownloadString(url);
            }
        }

        private static string Attr(string tag, string name)
        {
            var m = Regex.Match(tag, name + "\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
            m = Regex.Match(tag, name + "\\s*=\\s*'([^']*)'", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }
    }
}
