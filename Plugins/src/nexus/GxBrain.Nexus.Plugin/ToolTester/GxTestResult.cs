using System;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    public class GxTestResult
    {
        public string ToolName { get; set; }
        public GxTestPhase Phase { get; set; }
        public string ObjectName { get; set; }
        public string ObjectType { get; set; }
        public string Prueba { get; set; }
        public bool Success { get; set; }
        public string Error { get; set; }
        public object Data { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public TimeSpan Duration => EndTime - StartTime;
        public string PhasePrefix => Phase.ToLogPrefix();

        public static GxTestResult Ok(string toolName, GxTestPhase phase,
            string objectName = null, string objectType = null, object data = null,
            string prueba = null)
        {
            return new GxTestResult
            {
                ToolName = toolName,
                Phase = phase,
                ObjectName = objectName,
                ObjectType = objectType,
                Prueba = prueba,
                Success = true,
                Data = data,
                StartTime = DateTime.Now,
                EndTime = DateTime.Now
            };
        }

        public static GxTestResult Fail(string toolName, GxTestPhase phase,
            string error, string objectName = null, string objectType = null,
            string prueba = null)
        {
            return new GxTestResult
            {
                ToolName = toolName,
                Phase = phase,
                ObjectName = objectName,
                ObjectType = objectType,
                Prueba = prueba,
                Success = false,
                Error = error,
                StartTime = DateTime.Now,
                EndTime = DateTime.Now
            };
        }

        public string ToLogLine()
        {
            var ts = StartTime.ToString("HH:mm:ss");
            var obj = string.IsNullOrEmpty(ObjectName) ? "" : $" {ObjectName}/{ObjectType}";
            var prb = string.IsNullOrEmpty(Prueba) ? "" : $" [{Prueba}]";
            if (Success)
            {
                return $"{ts} {PhasePrefix} {ToolName}{obj}{prb} → OK ({(int)Duration.TotalMilliseconds}ms)";
            }
            else
            {
                var msg = Error ?? "Error desconocido";
                var err = msg;
                return $"{ts} {PhasePrefix} {ToolName}{obj}{prb} → FAIL: {err}";
            }
        }
    }
}