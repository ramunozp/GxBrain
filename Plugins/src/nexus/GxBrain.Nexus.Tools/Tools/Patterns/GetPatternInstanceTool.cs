using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class GetPatternInstanceTool : KbToolBase
    {
        public override string Name => "get_pattern_instance";

        public override string Description =>
            "Lee la instancia de un patrón (WorkWithPlus por defecto, o cualquier patrón instalado) de un objeto: " +
            "grillas, filtros, órdenes, acciones, atributos, etc. como árbol normalizado (format=tree) o XML crudo " +
            "recortado (format=xml). 'objectName' puede ser el objeto padre (ej. la Transaction) o el nombre de la " +
            "instancia. Usa 'path' (ej. instance/level/selection) para pedir solo un sub-árbol. SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Objeto padre con el patrón aplicado (ej. Transaction) o nombre de la instancia."),
            Optional("objectType", "string", "Tipo del objeto padre (opcional, ayuda a desambiguar)."),
            Optional("patternName", "string", "Patrón (default WorkWithPlus; alias WW+).", "WorkWithPlus"),
            Optional("format", "string", "tree (default) o xml.", "tree", new List<string> { "tree", "xml" }),
            Optional("path", "string", "Sub-árbol a devolver, ej. instance/level/selection. Vacío = raíz."),
            Optional("maxDepth", "number", "Profundidad máxima del árbol (default 6).", 6),
            Optional("maxNodes", "number", "Máximo de nodos del árbol (default 400).", 400),
            Optional("maxChars", "number", "Máximo de caracteres para format=xml (default 60000).", 60000)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            string format = (GetString(parameters, "format", "tree") ?? "tree").Trim().ToLowerInvariant();
            string path = GetString(parameters, "path");
            int maxDepth = GetInt(parameters, "maxDepth", 6);
            int maxNodes = GetInt(parameters, "maxNodes", 400);
            int maxChars = GetInt(parameters, "maxChars", 60000);

            if (format != "tree" && format != "xml")
                return ToolResult.Fail("format debe ser 'tree' o 'xml'.");

            Log.Info($"[Sesión {session.SessionId}] get_pattern_instance '{name}' patrón='{patternName}' format={format} path='{path}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                var inst = access.FindInstance(model, def, name, type, out var parent, out error);
                if (inst == null) return ToolResult.Fail(error);

                string xml = access.GetInstanceXml(inst);
                if (xml == null)
                    return ToolResult.Fail($"No se pudo leer el contenido de la instancia '{inst.Name}' (ver log del plugin).");

                string installed = def.Version?.ToString();
                string instVersion = PatternAccess.Version(inst);
                string versionWarning = !string.IsNullOrEmpty(instVersion) && !string.IsNullOrEmpty(installed) &&
                                        !string.Equals(instVersion, installed, StringComparison.Ordinal)
                    ? $"La instancia fue guardada con la versión {instVersion} del patrón; la instalada es {installed}. Se leyó sin convertir."
                    : null;

                if (format == "xml")
                {
                    string body = xml;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        body = PatternXmlTree.SubtreeXml(xml, path, out var subError);
                        if (body == null) return ToolResult.Fail(subError);
                    }
                    body = PatternXmlTree.Clip(body, maxChars, out bool clipped);
                    return ToolResult.Ok(new
                    {
                        instance = inst.Name,
                        parent = parent?.Name,
                        pattern = def.Name,
                        patternVersion = instVersion,
                        path = path ?? "",
                        format = "xml",
                        truncated = clipped,
                        totalChars = xml.Length,
                        warning = versionWarning,
                        xml = body
                    });
                }

                var tree = PatternXmlTree.Build(xml, path, maxDepth, maxNodes);
                if (tree.Error != null) return ToolResult.Fail(tree.Error);

                return ToolResult.Ok(new
                {
                    instance = inst.Name,
                    parent = parent?.Name,
                    parentType = PatternAccess.TypeName(parent),
                    pattern = def.Name,
                    patternVersion = instVersion,
                    path = path ?? "",
                    matchCount = tree.MatchCount,
                    nodeCount = tree.NodeCount,
                    truncated = tree.Truncated,
                    warning = versionWarning,
                    hint = tree.Truncated
                        ? "Árbol recortado: pide un sub-árbol con 'path' o sube maxDepth/maxNodes."
                        : null,
                    root = tree.Root
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_pattern_instance '{name}'.", ex);
                throw;
            }
        }
    }
}
