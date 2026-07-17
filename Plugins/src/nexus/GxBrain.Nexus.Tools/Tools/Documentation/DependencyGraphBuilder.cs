using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Arma el flowchart de dependencias entre userObjects DIRECTO desde el grafo ya calculado
    /// por GenerateKbDocumentationTool (userRefs), en vez de dejar que el LLM lo redacte a mano
    /// leyendo texto. Esto elimina el riesgo de relaciones omitidas/inventadas y ahorra tokens,
    /// sobre todo en modelos gratis/débiles con poco contexto.
    /// También clasifica cada objeto en una capa (UI/lógica/datos/vistas/externos) según su
    /// TIPO real de GeneXus, para que el agrupamiento por subgraph no dependa del criterio
    /// (variable de corrida a corrida) del LLM.
    /// </summary>
    public static class DependencyGraphBuilder
    {
        private class LayerStyle
        {
            public string Key;
            public string Label;
            public string Fill;
            public string Stroke;
        }

        // Misma paleta ya usada en el prompt del reporte (punto 7 de la Description),
        // para que este diagrama generado en código combine visualmente con el resto.
        private static readonly List<LayerStyle> Layers = new List<LayerStyle>
        {
            new LayerStyle { Key = "ui",            Label = "UI",                 Fill = "#ffe6cc", Stroke = "#ff6d00" },
            new LayerStyle { Key = "logica",        Label = "Lógica",             Fill = "#fff3bf", Stroke = "#f08c00" },
            new LayerStyle { Key = "datos",         Label = "Datos",              Fill = "#cfe8ff", Stroke = "#1c64f2" },
            new LayerStyle { Key = "vistas",        Label = "Vistas/Consultas",   Fill = "#d3f9d8", Stroke = "#2f9e44" },
            new LayerStyle { Key = "automatizacion",Label = "Automatización/RPA", Fill = "#ffd8a8", Stroke = "#e8590c" },
            new LayerStyle { Key = "externos",      Label = "Externos",          Fill = "#f1f3f5", Stroke = "#868e96" },
            new LayerStyle { Key = "otros",         Label = "Otros",             Fill = "#eef1f4", Stroke = "#adb5bd" }
        };

        private static readonly Dictionary<string, string> TypeToLayer =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Transaction", "datos" }, { "BC", "datos" }, { "Table", "datos" },

            { "WebPanel", "ui" }, { "WorkPanel", "ui" }, { "Panel", "ui" },
            { "WorkWith", "ui" }, { "MasterPage", "ui" }, { "Menu", "ui" }, { "Dashboard", "ui" },

            { "Procedure", "logica" }, { "DataProvider", "logica" }, { "DataSelector", "logica" },
            { "BPD", "logica" }, { "API", "logica" },

            { "Report", "vistas" }, { "Query", "vistas" }, { "DataView", "vistas" },

            { "ExternalObject", "externos" }, { "WebComponent", "externos" },
            { "UserControl", "externos" }, { "URLRewrite", "externos" }
        };

        /// <summary>Capa (UI/lógica/datos/vistas/automatización/externos/otros) para un tipo de objeto GeneXus.</summary>
        public static string LayerFor(string objectType)
        {
            if (!string.IsNullOrEmpty(objectType) && TypeToLayer.TryGetValue(objectType, out var layer))
                return layer;
            return "otros";
        }

        public class Result
        {
            public string Diagram;   // código D2 (reemplaza al ex 'Mermaid' — ver migración 2026-07-15)
            public string GraphJson;
            /// <summary>Cada entrada es un grupo de objetos que se llaman entre sí en ciclo (SCC size > 1).</summary>
            public List<List<string>> Cycles;
        }

        /// <summary>
        /// nodes: nombre → tipo de objeto (todos los userObjects). edges: nombre → nombres a los
        /// que referencia (solo dentro de userObjects; ya viene así de userRefs).
        /// </summary>
        public static Result Build(IReadOnlyDictionary<string, string> nodes,
            IReadOnlyDictionary<string, List<string>> edges)
        {
            var cycles = FindCycles(nodes.Keys, edges);
            var cycleNodes = new HashSet<string>(cycles.SelectMany(c => c), StringComparer.OrdinalIgnoreCase);

            var diagram = BuildD2(nodes, edges, cycleNodes);
            var json = BuildGraphJson(nodes, edges, cycleNodes);

            return new Result { Diagram = diagram, GraphJson = json, Cycles = cycles };
        }

        /// <summary>
        /// Mapa de navegación entre pantallas: mismo grafo de referencias, pero filtrado a solo
        /// objetos de capa "ui" (WebPanel, Panel, WorkPanel, WorkWith, MasterPage, Menu,
        /// Dashboard) — de qué pantalla se puede llegar a cuál. Se arma en código (no lo redacta
        /// el LLM) por el mismo motivo que el flowchart de dependencias: cero riesgo de omitir o
        /// inventar una transición.
        /// </summary>
        public static string BuildUiNavigationMap(IReadOnlyDictionary<string, string> nodes,
            IReadOnlyDictionary<string, List<string>> edges)
        {
            var uiNodes = nodes.Where(kv => LayerFor(kv.Value) == "ui")
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            if (uiNodes.Count == 0) return null;

            var uiEdges = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in edges)
            {
                if (!uiNodes.ContainsKey(kv.Key)) continue;
                var targets = kv.Value.Where(t => uiNodes.ContainsKey(t)).ToList();
                if (targets.Count > 0) uiEdges[kv.Key] = targets;
            }

            var sb = new StringBuilder();
            sb.AppendLine("classes: {");
            sb.AppendLine("  ui: { style.fill: \"#ffe6cc\"; style.stroke: \"#ff6d00\" }");
            sb.AppendLine("}");
            foreach (var name in uiNodes.Keys)
                sb.AppendLine($"{SanitizeId(name)}: {{ label: \"{EscapeLabel(name)}\"; class: ui }}");
            foreach (var kv in uiEdges)
                foreach (var target in kv.Value)
                    sb.AppendLine($"{SanitizeId(kv.Key)} -> {SanitizeId(target)}");

            return sb.ToString();
        }

        private static string SanitizeId(string name)
        {
            var cleaned = Regex.Replace(name ?? "", @"[^A-Za-z0-9_]", "_");
            if (cleaned.Length == 0 || char.IsDigit(cleaned[0])) cleaned = "n_" + cleaned;
            return "n_" + cleaned;
        }

        private static string BuildD2(IReadOnlyDictionary<string, string> nodes,
            IReadOnlyDictionary<string, List<string>> edges, HashSet<string> cycleNodes)
        {
            var sb = new StringBuilder();

            var byLayer = nodes.Keys
                .GroupBy(n => LayerFor(nodes[n]))
                .ToDictionary(g => g.Key, g => g.ToList());

            // Mapa nodo → contenedor de capa, para poder armar las conexiones con el path
            // completo ("LAYER.n_Foo -> LAYER2.n_Bar") que D2 exige entre contenedores distintos.
            var layerOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in byLayer)
                foreach (var name in kv.Value)
                    layerOf[name] = kv.Key.ToUpperInvariant();

            sb.AppendLine("classes: {");
            foreach (var layer in Layers.Where(l => byLayer.ContainsKey(l.Key)))
            {
                sb.AppendLine($"  {layer.Key}: {{ style.fill: \"{layer.Fill}\"; style.stroke: \"{layer.Stroke}\" }}");
                sb.AppendLine($"  {layer.Key}_ciclo: {{ style.fill: \"{layer.Fill}\"; style.stroke: \"#d1242f\"; style.stroke-width: 3 }}");
            }
            sb.AppendLine("}");

            foreach (var layer in Layers.Where(l => byLayer.ContainsKey(l.Key)))
            {
                sb.AppendLine($"{layer.Key.ToUpperInvariant()}: {{");
                sb.AppendLine($"  label: \"{layer.Label}\"");
                foreach (var name in byLayer[layer.Key])
                {
                    var cls = cycleNodes.Contains(name) ? layer.Key + "_ciclo" : layer.Key;
                    sb.AppendLine($"  {SanitizeId(name)}: {{ label: \"{EscapeLabel(name)}\"; class: {cls} }}");
                }
                sb.AppendLine("}");
            }

            foreach (var kv in edges)
            {
                if (!nodes.ContainsKey(kv.Key)) continue;
                foreach (var target in kv.Value)
                {
                    if (!nodes.ContainsKey(target)) continue;
                    sb.AppendLine($"{layerOf[kv.Key]}.{SanitizeId(kv.Key)} -> {layerOf[target]}.{SanitizeId(target)}");
                }
            }

            return sb.ToString();
        }

        private static string EscapeLabel(string name) =>
            (name ?? "").Replace("\"", "'");

        private static string BuildGraphJson(IReadOnlyDictionary<string, string> nodes,
            IReadOnlyDictionary<string, List<string>> edges, HashSet<string> cycleNodes)
        {
            var jsonNodes = nodes.Keys.Select(name => new
            {
                id = name,
                type = nodes[name],
                layer = LayerFor(nodes[name]),
                cycle = cycleNodes.Contains(name)
            }).ToList();

            var jsonEdges = new List<object>();
            foreach (var kv in edges)
            {
                if (!nodes.ContainsKey(kv.Key)) continue;
                foreach (var target in kv.Value)
                {
                    if (!nodes.ContainsKey(target)) continue;
                    jsonEdges.Add(new { from = kv.Key, to = target });
                }
            }

            return JsonConvert.SerializeObject(new { nodes = jsonNodes, edges = jsonEdges });
        }

        /// <summary>
        /// Componentes fuertemente conexas de tamaño mayor a 1 (algoritmo de Tarjan) = grupos de
        /// objetos que se llaman entre sí en ciclo directa o indirectamente. Útil para la sección
        /// Calidad del Modelo: un ciclo de llamadas suele ser señal de acoplamiento a revisar.
        /// </summary>
        private static List<List<string>> FindCycles(IEnumerable<string> allNodes,
            IReadOnlyDictionary<string, List<string>> edges)
        {
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var low = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            var result = new List<List<string>>();
            int counter = 0;

            void StrongConnect(string v)
            {
                index[v] = counter; low[v] = counter; counter++;
                stack.Push(v); onStack.Add(v);

                if (edges.TryGetValue(v, out var neighbors))
                {
                    foreach (var w in neighbors)
                    {
                        if (!index.ContainsKey(w))
                        {
                            StrongConnect(w);
                            low[v] = Math.Min(low[v], low[w]);
                        }
                        else if (onStack.Contains(w))
                        {
                            low[v] = Math.Min(low[v], index[w]);
                        }
                    }
                }

                if (low[v] == index[v])
                {
                    var component = new List<string>();
                    string w;
                    do
                    {
                        w = stack.Pop();
                        onStack.Remove(w);
                        component.Add(w);
                    } while (!string.Equals(w, v, StringComparison.OrdinalIgnoreCase));

                    bool selfLoop = component.Count == 1
                        && edges.TryGetValue(v, out var self) && self.Contains(v, StringComparer.OrdinalIgnoreCase);
                    if (component.Count > 1 || selfLoop)
                        result.Add(component);
                }
            }

            foreach (var node in allNodes)
                if (!index.ContainsKey(node))
                    StrongConnect(node);

            return result;
        }
    }
}
