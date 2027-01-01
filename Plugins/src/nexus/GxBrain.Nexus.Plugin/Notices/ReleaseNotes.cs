using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Notices
{
    /// <summary>Arma las notas de las versiones pendientes, cada una con su encabezado.</summary>
    public static class ReleaseNotes
    {
        private const string ReleasesUrl = "https://github.com/ramunozp/GxBrain/releases";

        /// <summary>
        /// Une las notas en el orden recibido (de la más nueva a la más vieja). Con <paramref name="mayHaveMore"/>
        /// agrega al final el enlace a las versiones que no entraron en la consulta.
        /// </summary>
        public static string Build(IEnumerable<KeyValuePair<string, JObject>> pending, bool mayHaveMore)
        {
            var notes = string.Join("\n\n", pending.Select(p => Section(p.Key, p.Value)));
            if (mayHaveMore)
                notes += "\n\nPuede haber versiones anteriores que no aparecen aquí: " + ReleasesUrl;
            return notes;
        }

        private static string Section(string version, JObject release)
        {
            var body = ((string)release["body"] ?? "").Replace("\r", "").Trim();
            // El encabezado ya está si la primera línea es "## <versión>", con o sin fecha.
            if (Regex.IsMatch(body, @"\A##[ \t]+" + Regex.Escape(version) + @"(?![\w.])")) return body;

            var header = "## " + version;
            if (DateTimeOffset.TryParse((string)release["published_at"], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date))
                header += " - " + date.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return body.Length == 0 ? header : header + "\n" + body;
        }
    }
}
