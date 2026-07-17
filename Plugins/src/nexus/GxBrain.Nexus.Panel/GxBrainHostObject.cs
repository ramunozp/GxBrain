using System;
using System.Collections.Generic;
using System.Text;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    public static class GxBrainHostObject
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GxBrainHostObject));

        public static string GetAvailableModelsStatic(string workDir)
        {
            try
            {
                var output = OpenCodeHelper.ExecuteCommand("models", workingDirectory: workDir, timeoutSeconds: 15);
                return ParseModelsOutput(output ?? string.Empty);
            }
            catch { return "[]"; }
        }

        private static string ParseModelsOutput(string output)
        {
            output = output.Trim();
            if (string.IsNullOrEmpty(output)) return "[]";
            var lines = new List<string>();
            foreach (var line in output.Split('\n'))
            {
                var l = line.Trim();
                if (!string.IsNullOrEmpty(l) && !l.StartsWith("#") && l.Contains("/"))
                    lines.Add(l);
            }
            var sb = new StringBuilder("[");
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) sb.Append(",");
                var id    = lines[i];
                var slash = id.LastIndexOf('/');
                var name  = slash >= 0 ? id.Substring(slash + 1) : id;
                sb.Append("{\"id\":\"").Append(EscJson(id))
                  .Append("\",\"name\":\"").Append(EscJson(name))
                  .Append("\"}");
            }
            return sb.Append("]").ToString();
        }

        private static string EscJson(string s) =>
            s?.Replace("\\", "\\\\").Replace("\"", "\\\"") ?? string.Empty;
    }
}
