using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Plugin.Mcp.Diff
{
    // Cómputo de diff línea a línea + render HTML.
    public partial class DiffBuilder
    {
        private static DiffResult MakeDiff(string objName, string objType, string partName,
            string before, string after)
        {
            return new DiffResult
            {
                ObjectName    = objName,
                ObjectType    = objType,
                PartName      = partName,
                ContentBefore = before ?? string.Empty,
                ContentAfter  = after  ?? string.Empty,
                HtmlContent   = RenderHtml(objName, objType, partName, before ?? string.Empty, after ?? string.Empty),
                HasChanges    = before != after
            };
        }

        public static System.Collections.Generic.List<DiffResult> MergeByObject(System.Collections.Generic.IEnumerable<DiffResult> diffs)
        {
            var outList = new System.Collections.Generic.List<DiffResult>();
            if (diffs == null) return outList;

            foreach (var objGroup in diffs.GroupBy(d => (d.ObjectType ?? "") + ":" + (d.ObjectName ?? "")))
            {
                var objItems = objGroup.ToList();
                if (objItems.Count == 1)
                {
                    outList.Add(objItems[0]);
                }
                else
                {
                    var objFirst = objItems[0];
                    var objectKey = objFirst.ObjectName;
                    var sbB = new StringBuilder();
                    var sbA = new StringBuilder();
                    foreach (var partGroup in objItems.GroupBy(i => i.PartName ?? ""))
                    {
                        var first = partGroup.First();
                        var last  = partGroup.Last();
                        var name = string.IsNullOrEmpty(first.PartName) ? "contenido" : first.PartName;
                        var header = "── " + name + " ──";
                        sbB.Append(header).Append('\n').Append(first.ContentBefore ?? "").Append("\n\n");
                        sbA.Append(header).Append('\n').Append(last.ContentAfter ?? "").Append("\n\n");
                    }
                    outList.Add(new DiffResult
                    {
                        ObjectName    = objFirst.ObjectName,
                        ObjectType    = objFirst.ObjectType,
                        PartName      = objectKey,
                        ContentBefore = sbB.ToString().TrimEnd(),
                        ContentAfter  = sbA.ToString().TrimEnd(),
                        HasChanges    = true
                    });
                }
            }
            return outList;
        }

        internal static string RenderHtml(string objName, string objType, string partName,
            string before, string after)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<div class=\"gx-diff\" style=\"font-family:monospace;font-size:13px;\">");
            sb.AppendLine($"  <div style=\"background:#1e1e1e;color:#ccc;padding:4px 8px;\"><b>{HtmlEncode(objType)}:{HtmlEncode(objName)}</b> — {HtmlEncode(partName)}</div>");
            sb.AppendLine("  <pre style=\"margin:0;padding:8px;background:#111;color:#ddd;overflow-x:auto;\">");

            foreach (var (op, line) in ComputeDiff(before, after))
            {
                string color  = op == '+' ? "#4ec9b0" : op == '-' ? "#f44747" : "#888";
                string prefix = op == ' ' ? "  " : $"{op} ";
                sb.AppendLine($"<span style=\"color:{color}\">{prefix}{HtmlEncode(line)}</span>");
            }

            sb.AppendLine("  </pre>");
            sb.AppendLine("</div>");
            return sb.ToString();
        }

        internal static List<(char op, string line)> ComputeDiff(string before, string after)
        {
            var bLines = SplitLines(before);
            var aLines = SplitLines(after);
            int m = bLines.Count, n = aLines.Count;

            var dp = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
                for (int j = n - 1; j >= 0; j--)
                    dp[i, j] = bLines[i] == aLines[j]
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            var result = new List<(char, string)>();
            int bi = 0, ai = 0;
            while (bi < m || ai < n)
            {
                if (bi < m && ai < n && bLines[bi] == aLines[ai])
                { result.Add((' ', bLines[bi])); bi++; ai++; }
                else if (ai < n && (bi >= m || dp[bi, ai + 1] >= dp[bi + 1, ai]))
                { result.Add(('+', aLines[ai])); ai++; }
                else
                { result.Add(('-', bLines[bi])); bi++; }
            }
            return result;
        }

        private static List<string> SplitLines(string text) =>
            string.IsNullOrEmpty(text)
                ? new List<string>()
                : new List<string>(text.Split('\n'));

        private static string HtmlEncode(string s) =>
            s?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") ?? string.Empty;

        private static bool IsBuiltinEvent(string name) =>
            name == "Start" || name == "Refresh" || name == "Load"
            || name == "After Trn" || name == "Exit";
    }
}
