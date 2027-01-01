using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Xml;
using Artech.Packages.Patterns.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class FindWwpUsageTool : KbToolBase
    {
        public override string Name => "find_wwp_usage";

        public override string Description =>
            "Busca dónde se usa un nombre (atributo, variable, procedimiento, acción...) dentro de las instancias de un " +
            "patrón (WorkWithPlus por defecto): columnas, filtros, órdenes, condiciones, acciones. Complementa " +
            "find_attribute_usage, que no mira las instancias. Cada coincidencia trae un 'path' para get_pattern_instance. " +
            "SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name", "string", "Nombre a buscar, como palabra completa y sin distinguir mayúsculas."),
            Optional("patternName", "string", "Patrón (default WorkWithPlus; alias WW+).", "WorkWithPlus"),
            Optional("parentContains", "string", "Busca solo en instancias cuyo objeto padre contiene este texto."),
            Optional("maxResults", "number", "Máximo de coincidencias (default 100).", 100),
            Optional("maxSeconds", "number", "Tiempo máximo del barrido en segundos (default 30).", 30)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "name");
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            string parentContains = GetString(parameters, "parentContains");
            int max = Math.Max(1, GetInt(parameters, "maxResults", 100));
            int maxSeconds = Math.Max(1, GetInt(parameters, "maxSeconds", 30));
            if (string.IsNullOrWhiteSpace(name)) return ToolResult.Fail("El parámetro 'name' está vacío.");

            Log.Info($"[Sesión {session.SessionId}] find_wwp_usage '{name}' patrón='{patternName}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                var sw = Stopwatch.StartNew();
                var matches = new List<object>();
                var unreadable = new List<string>();
                int searched = 0;
                string stopped = null;
                foreach (var inst in PatternInstance.GetInstances(model, def, PatternInstance.OpenOptions.SkipUpdate))
                {
                    if (inst == null) continue;
                    if (sw.Elapsed.TotalSeconds >= maxSeconds) { stopped = "maxSeconds"; break; }

                    var parent = inst.KBObject;
                    if (!string.IsNullOrWhiteSpace(parentContains) &&
                        (parent?.Name ?? "").IndexOf(parentContains, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    string xml = access.GetInstanceXml(inst);
                    if (xml == null) { unreadable.Add(inst.Name); continue; }

                    List<PatternUsageMatch> found;
                    // Uno más que el cupo: distingue "justo max" de "hay más".
                    try { found = PatternUsageFinder.Find(xml, name, max - matches.Count + 1); }
                    catch (XmlException ex)
                    {
                        Log.Warn($"find_wwp_usage: XML inválido en '{inst.Name}': {ex.Message}");
                        unreadable.Add(inst.Name);
                        continue;
                    }
                    searched++;
                    foreach (var m in found)
                    {
                        if (matches.Count >= max) { stopped = "maxResults"; break; }
                        matches.Add(new
                        {
                            instance = inst.Name,
                            parent = parent?.Name,
                            m.path,
                            m.elementType,
                            m.field,
                            m.value
                        });
                    }
                    if (stopped != null) break;
                }
                Log.Info($"[Patterns] find_wwp_usage '{name}': {matches.Count} coincidencias en {searched} instancias, {sw.ElapsedMilliseconds} ms.");

                return ToolResult.Ok(new
                {
                    name,
                    pattern = def.Name,
                    count = matches.Count,
                    instancesSearched = searched,
                    truncated = stopped != null,
                    stoppedBy = stopped,
                    unreadableInstances = unreadable.Count == 0 ? null : unreadable,
                    matches
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en find_wwp_usage '{name}'.", ex);
                throw;
            }
        }
    }
}
