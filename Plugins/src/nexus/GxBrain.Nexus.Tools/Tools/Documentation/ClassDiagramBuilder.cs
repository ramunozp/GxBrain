using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Parts.SDT;
using Artech.Udm.Framework;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxTransaction = Artech.Genexus.Common.Objects.Transaction;
using GxSDT = Artech.Genexus.Common.Objects.SDT;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Arma el diagrama de clases (D2, shape: class) DIRECTO desde el SDK, para todos los tipos
    /// de objeto que tienen estructura tipada (Transaction/BC vía TablePart, SDT vía SDTPart, y
    /// cualquier objeto con VariablesPart: Procedure, WebPanel, Panel, WorkPanel, DataProvider,
    /// Report, MasterPage, WorkWith, API) — sin texto de por medio, el LLM lo inserta tal cual.
    /// Migrado de Mermaid classDiagram a D2 el 2026-07-15 (ver D2Rules en DocumentationPipeline).
    /// </summary>
    public static class ClassDiagramBuilder
    {
        public static string Build(IEnumerable<KBObject> userObjects)
        {
            var sb = new StringBuilder();

            AppendClassDefs(sb);

            foreach (var obj in userObjects)
            {
                var type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                var members = MembersFor(obj, type);
                if (members == null || members.Count == 0) continue;

                var className = SanitizeClassName(obj.Name);
                sb.AppendLine($"{className}: {{");
                sb.AppendLine("  shape: class");
                sb.AppendLine($"  class: {DependencyGraphBuilder.LayerFor(type)}");
                foreach (var m in members)
                    sb.AppendLine($"  {m}");
                sb.AppendLine("}");
            }

            return sb.ToString();
        }

        private static void AppendClassDefs(StringBuilder sb)
        {
            sb.AppendLine("classes: {");
            sb.AppendLine("  ui: { style.fill: \"#ffe6cc\"; style.stroke: \"#ff6d00\" }");
            sb.AppendLine("  logica: { style.fill: \"#fff3bf\"; style.stroke: \"#f08c00\" }");
            sb.AppendLine("  datos: { style.fill: \"#cfe8ff\"; style.stroke: \"#1c64f2\" }");
            sb.AppendLine("  vistas: { style.fill: \"#d3f9d8\"; style.stroke: \"#2f9e44\" }");
            sb.AppendLine("  automatizacion: { style.fill: \"#ffd8a8\"; style.stroke: \"#e8590c\" }");
            sb.AppendLine("  externos: { style.fill: \"#f1f3f5\"; style.stroke: \"#868e96\" }");
            sb.AppendLine("  otros: { style.fill: \"#eef1f4\"; style.stroke: \"#adb5bd\" }");
            sb.AppendLine("}");
        }

        private static List<string> MembersFor(KBObject obj, string type)
        {
            if (string.Equals(type, "Transaction", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "BC", StringComparison.OrdinalIgnoreCase))
                return TransactionMembers(obj as GxTransaction);

            if (string.Equals(type, "SDT", StringComparison.OrdinalIgnoreCase))
                return SdtMembers(obj as GxSDT);

            if (KbObjectPartRegistry.HasPart(type, GxPart.Variables))
                return VariableMembers(obj);

            return null;
        }

        // D2 (shape: class): cada línea es 'clave: tipo' — la clave es el nombre del campo, el
        // valor su tipo (a diferencia de Mermaid classDiagram, que era '+tipo nombre'). Las
        // marcas PK/FK van como sufijo de texto en el tipo (D2 shape:class no tiene un sistema
        // de constraints como sql_table).
        private static List<string> TransactionMembers(GxTransaction trn)
        {
            var result = new List<string>();
            if (trn == null) return result;

            var level = trn.Structure?.GetLevels().FirstOrDefault();
            if (level == null) return result;

            foreach (TransactionAttribute ta in level.Attributes)
            {
                var marks = new List<string>();
                if (ta.IsKey) marks.Add("PK");
                if (ta.IsForeignKey) marks.Add("FK");
                var suffix = marks.Count > 0 ? $" [{string.Join(",", marks)}]" : "";
                result.Add($"+{Sanitize(ta.Attribute?.Name)}: {QuoteType($"{ta.Attribute?.Type}{suffix}")}");
            }
            return result;
        }

        private static List<string> SdtMembers(GxSDT sdt)
        {
            var result = new List<string>();
            if (sdt == null) return result;

            var root = sdt.SDTStructure?.Root as SDTLevel;
            if (root == null) return result;

            foreach (var i in root.Items)
            {
                if (i is SDTItem item)
                {
                    var coll = item.IsCollection ? "[]" : "";
                    result.Add($"+{Sanitize(item.Name)}: {QuoteType($"{item.Type}{coll}")}");
                }
                else if (i is SDTLevel subLevel)
                {
                    var coll = subLevel.IsCollection ? "[]" : "";
                    result.Add($"+{Sanitize(subLevel.Name)}: {QuoteType("sub-nivel" + coll)}");
                }
            }
            return result;
        }

        private static List<string> VariableMembers(KBObject obj)
        {
            var result = new List<string>();
            var vp = obj.Parts.Get<VariablesPart>();
            if (vp?.Variables == null) return result;

            foreach (var v in vp.Variables)
                result.Add($"+{Sanitize(v.Name)}: {QuoteType(v.Type.ToString())}");
            return result;
        }

        private static string Sanitize(string name) =>
            Regex.Replace(name ?? "", @"[^\w]", "_");

        // El VALOR de un campo (el tipo GeneXus) puede traer '[', espacios u otros caracteres
        // que rompen el parser de D2 si van sin comillas (verificado: 'Numeric [PK]' sin comillas
        // da "unexpected text after unquoted string") — se encierra siempre entre comillas.
        private static string QuoteType(string type) =>
            "\"" + (type ?? "").Replace("\"", "'") + "\"";

        private static string SanitizeClassName(string name)
        {
            var cleaned = Regex.Replace(name ?? "", @"[^A-Za-z0-9_]", "_");
            if (cleaned.Length == 0 || char.IsDigit(cleaned[0])) cleaned = "C_" + cleaned;
            return cleaned;
        }
    }
}
