using System;
using System.Collections.Generic;
using System.Text;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Arma el diagrama de modelo de datos (D2, shape: sql_table) DIRECTO desde el SDK — mismo
    /// criterio que ClassDiagramBuilder/DependencyGraphBuilder para dependencyDiagram/classDiagram:
    /// el LLM lo pega tal cual, no lo redacta a mano.
    ///
    /// Se creó porque dejar que el LLM escribiera este diagrama a mano (instrucción textual en
    /// GenerateKbDocumentationTool) resultó poco confiable: en dos rondas de reportes reales
    /// (2026-07-16) el modelo no aplicó el 'style.font-color' pedido para el título de cabecera
    /// de cada tabla, que sin eso queda con el color de borde de la clase (ej. "#1c64f2" sobre
    /// fondo "#cfe8ff") — visualmente todo-azul, reportado como feo/ilegible por el usuario en
    /// tecnico_diagrama_5.svg. Aquí el color queda fijo en código, sin depender de que el LLM siga
    /// la instrucción al pie de la letra.
    /// </summary>
    internal static class DataModelDiagramBuilder
    {
        // Misma paleta 'datos' que ClassDiagramBuilder/DependencyGraphBuilder — font-color blanco
        // fijo en código (no vía prompt) porque sql_table pinta el título de cabecera con el
        // color de borde de la clase si no se fuerza el color de texto explícitamente.
        private const string ClassDef =
            "  datos: { style.fill: \"#cfe8ff\"; style.stroke: \"#1c64f2\"; style.font-color: \"#ffffff\" }";

        public static string Build(KBModel model)
        {
            var tables = new List<Table>();
            foreach (var t in Table.GetAll(model)) tables.Add(t);
            if (tables.Count == 0) return null;

            var sb = new StringBuilder();
            sb.AppendLine("classes: {");
            sb.AppendLine(ClassDef);
            sb.AppendLine("}");

            var relations = new List<string>();

            foreach (var table in tables)
            {
                var structure = table.TableStructure;
                var fkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (structure?.ForeignKeyAttributes != null)
                    foreach (TableAttribute fk in structure.ForeignKeyAttributes)
                        fkNames.Add(fk.Name);

                var tableName = SanitizeName(table.Name);
                sb.AppendLine($"{tableName}: {{");
                sb.AppendLine("  shape: sql_table");
                sb.AppendLine("  class: datos");

                if (structure?.Attributes != null)
                {
                    foreach (TableAttribute ta in structure.Attributes)
                    {
                        var marks = new List<string>();
                        if (ta.IsKey) marks.Add("PK");
                        if (fkNames.Contains(ta.Name)) marks.Add("FK");
                        var dataType = ta.Attribute?.Type.ToString() ?? "?";
                        var suffix = marks.Count > 0 ? " [" + string.Join(", ", marks) + "]" : "";
                        // Sin comillas, un tipo con corchetes ('Numeric [PK]') rompe el parser de
                        // D2 ("unexpected text after unquoted string") — mismo bug ya documentado
                        // y resuelto en ClassDiagramBuilder.QuoteType.
                        sb.AppendLine($"  {SanitizeName(ta.Name)}: {QuoteType(dataType + suffix)}");
                    }
                }
                sb.AppendLine("}");

                // FK → tabla padre: la relación del MER sale de las superordinadas (mismo dato
                // que BuildDataModel.referencesTo).
                if (table.SuperordinatedTables != null)
                    foreach (Artech.Genexus.Common.TableRelation rel in table.SuperordinatedTables)
                        if (rel.RelatedTable != null)
                            relations.Add($"{tableName} -> {SanitizeName(rel.RelatedTable.Name)}");
            }

            foreach (var rel in relations) sb.AppendLine(rel);

            return sb.ToString();
        }

        private static string QuoteType(string type) =>
            "\"" + (type ?? "").Replace("\"", "'") + "\"";

        private static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "obj";
            var sb = new StringBuilder();
            foreach (var c in name)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            var result = sb.ToString();
            return char.IsDigit(result[0]) ? "_" + result : result;
        }
    }
}
