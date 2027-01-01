using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class GetWwpSettingsTool : KbToolBase
    {
        public override string Name => "get_wwp_settings";

        public override string Description =>
            "Lee la configuración general de un patrón en la KB (WorkWithPlus por defecto): nombres de los objetos " +
            "generados, master pages, tema, etiquetas, grillas, filtros. Sin 'section' devuelve la lista de secciones; " +
            "con 'section', su contenido. Para un objeto puntual usa get_pattern_instance. SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("section", "string", "Sección a leer (ej. Objects, MasterPages) o ruta dentro de ella. Vacío = lista de secciones."),
            Optional("patternName", "string", "Patrón (default WorkWithPlus; alias WW+).", "WorkWithPlus"),
            Optional("format", "string", "tree (default) o xml.", "tree", new List<string> { "tree", "xml" }),
            Optional("maxDepth", "number", "Profundidad máxima del árbol (default 6).", 6),
            Optional("maxNodes", "number", "Máximo de nodos del árbol (default 400).", 400),
            Optional("maxChars", "number", "Máximo de caracteres para format=xml (default 60000).", 60000)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string section = GetString(parameters, "section")?.Trim();
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            string format = (GetString(parameters, "format", "tree") ?? "tree").Trim().ToLowerInvariant();
            if (format != "tree" && format != "xml")
                return ToolResult.Fail("format debe ser 'tree' o 'xml'.");

            Log.Info($"[Sesión {session.SessionId}] get_wwp_settings patrón='{patternName}' section='{section}' format={format}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                string xml = access.GetSettingsXml(model, def);
                if (string.IsNullOrWhiteSpace(xml))
                    return ToolResult.Ok(new
                    {
                        pattern = def.Name,
                        hasSettings = false,
                        note = $"La KB no tiene configuración guardada de {def.Name}: el patrón usa sus valores por defecto."
                    });

                var index = PatternXmlTree.Build(xml, null, 2, int.MaxValue);
                if (index.Error != null) return ToolResult.Fail(index.Error);
                var sections = (index.Root.children ?? new List<PatternNode>()).Select(c => c.type).Distinct().ToList();

                if (string.IsNullOrEmpty(section))
                    return ToolResult.Ok(new
                    {
                        pattern = def.Name,
                        hasSettings = true,
                        sections,
                        attributes = index.Root.attributes,
                        hint = "Vuelve a llamar con 'section' para ver el contenido."
                    });

                string path = NormalizeSection(section, sections);
                string available = " Secciones disponibles: " + string.Join(", ", sections) + ".";
                if (format == "xml")
                {
                    string body = PatternXmlTree.SubtreeXml(xml, path, out var subError);
                    if (body == null) return ToolResult.Fail(subError + available);
                    body = PatternXmlTree.Clip(body, GetInt(parameters, "maxChars", 60000), out bool clipped);
                    return ToolResult.Ok(new { pattern = def.Name, hasSettings = true, section = path, format, truncated = clipped, xml = body });
                }

                var tree = PatternXmlTree.Build(xml, path, GetInt(parameters, "maxDepth", 6), GetInt(parameters, "maxNodes", 400));
                if (tree.Error != null) return ToolResult.Fail(tree.Error + available);
                return ToolResult.Ok(new
                {
                    pattern = def.Name,
                    hasSettings = true,
                    section = path,
                    nodeCount = tree.NodeCount,
                    truncated = tree.Truncated,
                    note = "Solo aparecen los valores guardados; los que faltan usan el valor por defecto del patrón.",
                    root = tree.Root
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_wwp_settings '{patternName}'.", ex);
                throw;
            }
        }

        /// <summary>XPath distingue mayúsculas: corrige el primer tramo ("masterpages/x" -> "MasterPages/x").</summary>
        public static string NormalizeSection(string section, IEnumerable<string> sections)
        {
            int slash = section.IndexOf('/');
            string head = slash < 0 ? section : section.Substring(0, slash);
            string real = sections.FirstOrDefault(s => string.Equals(s, head, StringComparison.OrdinalIgnoreCase));
            return real == null ? section : real + (slash < 0 ? "" : section.Substring(slash));
        }
    }
}
