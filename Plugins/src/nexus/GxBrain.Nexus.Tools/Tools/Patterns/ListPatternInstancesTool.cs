using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Artech.Packages.Patterns.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class ListPatternInstancesTool : KbToolBase
    {
        public override string Name => "list_pattern_instances";

        public override string Description =>
            "Lista las instancias de un patrón instalado (WorkWithPlus por defecto; también WorkWith, " +
            "WorkWithDevices, Dashboard u otro) aplicadas en la KB: instancia, objeto padre, tipo, módulo, " +
            "fechas de última actualización/generación. SOLO LECTURA: no abre editores ni aplica el patrón. " +
            "Para ver el contenido de una instancia usa get_pattern_instance.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("patternName", "string", "Patrón a listar (default WorkWithPlus; alias WW+).", "WorkWithPlus"),
            Optional("parentType", "string", "Filtra por tipo del objeto padre (Transaction, WebPanel, Procedure, SDPanel...)."),
            Optional("nameContains", "string", "Filtra por texto contenido en el nombre del padre o de la instancia."),
            Optional("includeCounts", "boolean", "Incluye la cantidad de objetos generados por instancia (más lento).", false),
            Optional("maxResults", "number", "Máximo de instancias a devolver (default 200).", 200)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            string parentType = GetString(parameters, "parentType");
            string nameContains = GetString(parameters, "nameContains");
            bool includeCounts = GetBool(parameters, "includeCounts", false);
            int max = Math.Max(1, GetInt(parameters, "maxResults", 200));

            Log.Info($"[Sesión {session.SessionId}] Listando instancias del patrón '{patternName}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                int? total = null;
                try
                {
#if GX16
                    total = PatternInstance.GetInstances(model, def, PatternInstance.OpenOptions.SkipUpdate).Count();
                    Log.Info($"[Patterns][H2] GetInstances('{def.Name}') funciona: {total} instancias.");
#else
                    total = PatternInstance.GetInstancesKeys(model, def).Count();
                    Log.Info($"[Patterns][H2] GetInstancesKeys('{def.Name}') funciona: {total} claves.");
#endif
                }
                catch (Exception ex)
                {
                    Log.Warn($"[Patterns][H2] GetInstancesKeys falló: {ex.Message}");
                }

                var sw = Stopwatch.StartNew();
                var items = new List<object>();
                int opened = 0;
                bool truncated = false;
                foreach (var inst in PatternInstance.GetInstances(model, def, PatternInstance.OpenOptions.SkipUpdate))
                {
                    if (inst == null) continue;
                    opened++;
                    var parent = inst.KBObject;
                    string ptype = PatternAccess.TypeName(parent);

                    if (!string.IsNullOrWhiteSpace(parentType) &&
                        !string.Equals(ptype, parentType, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrWhiteSpace(nameContains) &&
                        (parent?.Name ?? "").IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (inst.Name ?? "").IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    if (items.Count >= max) { truncated = true; break; }

                    int? generated = null;
                    if (includeCounts)
                    {
                        try { generated = inst.GeneratedObjects?.Count(); }
                        catch (Exception ex) { Log.Warn($"list_pattern_instances: GeneratedObjects de '{inst.Name}' falló: {ex.Message}"); }
                    }

                    items.Add(new
                    {
                        instanceName = inst.Name,
                        parent = parent?.Name,
                        parentType = ptype,
                        module = parent?.Module?.Name,
                        patternVersion = PatternAccess.Version(inst),
#if GX16
                        // PatternInstance no expone LastInstanceUpdate/LastInstanceGeneration en GX16.
                        lastUpdate = (string)null,
                        lastGeneration = (string)null,
#else
                        lastUpdate = PatternAccess.Iso(inst.LastInstanceUpdate),
                        lastGeneration = PatternAccess.Iso(inst.LastInstanceGeneration),
#endif
                        generatedCount = generated
                    });
                }
                Log.Info($"[Patterns][H2] GetInstances('{def.Name}', SkipUpdate): {opened} instancias abiertas en {sw.ElapsedMilliseconds} ms, {items.Count} devueltas.");

                return ToolResult.Ok(new
                {
                    pattern = def.Name,
                    installedVersion = def.Version?.ToString(),
                    totalInstances = total,
                    count = items.Count,
                    truncated,
                    instances = items
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en list_pattern_instances ('{patternName}').", ex);
                throw;
            }
        }
    }
}
