using System;
using System.Collections.Generic;
using System.Text;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    public static class GxBrainHostObject
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GxBrainHostObject));

        /// <summary>Compatibilidad: devuelve solo el arreglo JSON de modelos ("[]" si falla).</summary>
        public static string GetAvailableModelsStatic(string workDir)
        {
            string error;
            return QueryModels(workDir, out error);
        }

        /// <summary>Devuelve {"models":[...],"error":"..."} (error vacío si todo salió bien).</summary>
        public static string GetAvailableModelsResult(string workDir)
        {
            string error;
            var models = QueryModels(workDir, out error);
            return "{\"models\":" + models + ",\"error\":\"" + EscJson(error ?? string.Empty) + "\"}";
        }

        private static string QueryModels(string workDir, out string error)
        {
            error = string.Empty;
            try
            {
                var output = OpenCodeHelper.ExecuteCommand("models", workingDirectory: workDir, timeoutSeconds: 30);
                int discarded;
                var json = ParseModelsOutput(output ?? string.Empty, out discarded);
                if (json == "[]")
                {
                    error = "opencode models no devolvió modelos (stdout=" + (output?.Length ?? 0) + " caracteres)";
                    Log.Warn("[HostObject] Lista vacía: stdoutLen=" + (output?.Length ?? 0) + " líneasDescartadas=" + discarded);
                }
                return json;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Error("[HostObject] Error obteniendo modelos de opencode", ex);
                return "[]";
            }
        }

        private static string ParseModelsOutput(string output, out int discarded)
        {
            discarded = 0;
            output = output.Trim();
            if (string.IsNullOrEmpty(output)) return "[]";
            var lines = new List<string>();
            foreach (var line in output.Split('\n'))
            {
                var l = line.Trim();
                if (!string.IsNullOrEmpty(l) && !l.StartsWith("#") && l.Contains("/"))
                    lines.Add(l);
                else if (!string.IsNullOrEmpty(l))
                    discarded++;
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
            s?.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ") ?? string.Empty;
    }
}
