using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    public class GxTestReport
    {
        public string RunLabel { get; set; } = "ALL";
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public TimeSpan TotalDuration => EndTime - StartTime;
        public List<GxTestResult> Results { get; set; } = new List<GxTestResult>();
        public int TotalCount => Results.Count;
        public int OkCount => Results.Count(r => r.Success);
        public int FailCount => Results.Count(r => !r.Success);
        public List<string> CreatedObjects { get; set; } = new List<string>();
        public string KbPath { get; set; }

        public void AddResult(GxTestResult result)
        {
            Results.Add(result);
        }

        public string GenerateSummary()
        {
            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine("  GxToolTester — REPORTE DE TEST");
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine($"  Fecha:           {StartTime:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"  Duración total:  {TotalDuration:hh\\:mm\\:ss\\.fff}");
            sb.AppendLine($"  KB:              {KbPath}");
            sb.AppendLine();
            sb.AppendLine("── Resumen ─────────────────────────────────────────────────────");
            sb.AppendLine($"  Total tools ejecutadas:  {TotalCount}");
            sb.AppendLine($"  Exitosas:               {OkCount}");
            sb.AppendLine($"  Fallidas:               {FailCount}");
            sb.AppendLine($"  % Éxito:                {(TotalCount > 0 ? (OkCount * 100.0 / TotalCount) : 0):F1}%");
            sb.AppendLine();

            if (CreatedObjects.Count > 0)
            {
                sb.AppendLine("── Objetos creados en GxBrain_Test ────────────────────────────");
                foreach (var obj in CreatedObjects)
                    sb.AppendLine($"  • {obj}");
                sb.AppendLine();
            }

            var failures = Results.Where(r => !r.Success).ToList();
            if (failures.Count > 0)
            {
                sb.AppendLine("── Detalle de fallos ──────────────────────────────────────────");
                foreach (var f in failures)
                {
                    sb.AppendLine($"  Tool:    {f.ToolName}");
                    if (!string.IsNullOrEmpty(f.ObjectName))
                        sb.AppendLine($"  Objeto:  {f.ObjectName} ({f.ObjectType})");
                    sb.AppendLine($"  Fase:    {f.Phase.ToDisplayString()}");
                    if (!string.IsNullOrEmpty(f.Prueba))
                        sb.AppendLine($"  Prueba:  {f.Prueba}");
                    sb.AppendLine($"  Error:   {f.Error}");
                    sb.AppendLine();
                }
            }

            var groupedByPhase = Results.GroupBy(r => r.Phase).ToDictionary(g => g.Key, g => g.ToList());
            sb.AppendLine("── Resultados por fase ─────────────────────────────────────────");
            foreach (var phase in new[] { GxTestPhase.Create, GxTestPhase.Read, GxTestPhase.Modify, GxTestPhase.Summary })
            {
                if (groupedByPhase.ContainsKey(phase))
                {
                    var phaseResults = groupedByPhase[phase];
                    var phaseOk = phaseResults.Count(r => r.Success);
                    var phaseFail = phaseResults.Count(r => !r.Success);
                    sb.AppendLine($"  {phase.ToDisplayString()}: {phaseOk} OK / {phaseFail} FAIL");
                }
            }
            sb.AppendLine();

            sb.AppendLine("── Recomendaciones ────────────────────────────────────────────");
            if (failures.Count > 0)
            {
                var notImplemented = failures.Where(f => f.Error != null && f.Error.Contains("pendiente")).ToList();
                if (notImplemented.Count > 0)
                {
                    sb.AppendLine($"  • {notImplemented.Count} tools requieren implementación SDK (Etapa 1)");
                }

                var sdkErrors = failures.Where(f => f.Error != null && f.Error.Contains("DesignModel")).ToList();
                if (sdkErrors.Count > 0)
                {
                    sb.AppendLine($"  • {sdkErrors.Count} tools requieren acceso a KB activa");
                }
            }
            else
            {
                sb.AppendLine("  ✓ Todas las tools pasaron exitosamente.");
            }

            sb.AppendLine();
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine("  FIN DEL REPORTE");
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            return sb.ToString();
        }

        public string SaveOkReport(string outputDirectory)
        {
            return SaveFullReport(outputDirectory);
        }

        public string SaveFullReport(string outputDirectory)
        {
            var ts       = StartTime.ToString("yyyy-MM-dd HH-mm-ss");
            // Sanitizar RunLabel: "SINGLE:get_part_content" tiene ':' ilegal en rutas Windows.
            var safeLabel = RunLabel;
            foreach (var ch in Path.GetInvalidFileNameChars())
                safeLabel = safeLabel.Replace(ch, '_');
            var fileName = $"tooltest_{safeLabel}_{ts}.md";

            Directory.CreateDirectory(outputDirectory);
            var path = Path.Combine(outputDirectory, fileName);

            var sb = new StringBuilder();
            sb.AppendLine($"# GxToolTester — {RunLabel}");
            sb.AppendLine();
            sb.AppendLine($"- **Fecha:** {StartTime:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"- **KB:** {KbPath}");
            sb.AppendLine($"- **Duración:** {TotalDuration:hh\\:mm\\:ss\\.fff}");
            sb.AppendLine($"- **Total:** {TotalCount} | **OK:** {OkCount} | **FAIL:** {FailCount}");
            sb.AppendLine();

            // Fallos primero (más importante)
            var failures = Results.Where(r => !r.Success).ToList();
            if (failures.Count > 0)
            {
                sb.AppendLine("## Fallos");
                sb.AppendLine();
                foreach (var f in failures)
                {
                    sb.AppendLine($"### {f.ToolName}");
                    if (!string.IsNullOrEmpty(f.ObjectName))
                        sb.AppendLine($"- **Objeto:** {f.ObjectName} ({f.ObjectType})");
                    sb.AppendLine($"- **Fase:** {f.Phase.ToDisplayString()}");
                    if (!string.IsNullOrEmpty(f.Prueba))
                        sb.AppendLine($"- **Prueba:** {f.Prueba}");
                    sb.AppendLine($"- **Error:** {f.Error}");
                    sb.AppendLine();
                }
            }

            // Todos los resultados
            sb.AppendLine("## Detalle completo");
            sb.AppendLine();
            sb.AppendLine("| Fase | Tool | Objeto | Resultado | Error |");
            sb.AppendLine("|------|------|--------|-----------|-------|");
            foreach (var r in Results)
            {
                var estado  = r.Success ? "OK" : "FAIL";
                var objeto  = string.IsNullOrEmpty(r.ObjectName) ? "-" : $"{r.ObjectName} ({r.ObjectType})";
                var error   = r.Success ? "-" : (r.Error ?? "").Replace("|", "/").Replace("\n", " ");
                sb.AppendLine($"| {r.Phase.ToLogPrefix()} | {r.ToolName} | {objeto} | {estado} | {error} |");
            }

            sb.AppendLine();
            sb.AppendLine($"---");
            sb.AppendLine($"*Generado por GxToolTester — {DateTime.Now:yyyy-MM-dd HH:mm:ss}*");

            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return path;
        }

        public string GenerateFullLog()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"GxToolTester Log — {StartTime:yyyy-MM-dd HH:mm:ss} — {KbPath}");
            sb.AppendLine(new string('=', 70));
            foreach (var r in Results)
            {
                sb.AppendLine(r.ToLogLine());
            }
            sb.AppendLine(new string('=', 70));
            sb.AppendLine($"Total: {TotalCount} | OK: {OkCount} | FAIL: {FailCount} | Duration: {TotalDuration:hh\\:mm\\:ss\\.fff}");
            return sb.ToString();
        }
    }
}