using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class GetGeneratedObjectsForInstanceTool : KbToolBase
    {
        public override string Name => "get_generated_objects_for_instance";

        public override string Description =>
            "Lista los objetos que un patrón genera a partir de un objeto padre (ej. WorkWithPlus de la Transaction " +
            "Cliente -> WWCliente, ViewCliente, procedimientos Export..., SDTs). Por cada objeto devuelve nombre, tipo, " +
            "módulo, rol (deducido por la plantilla de nombre de la definición) y las Parts legibles con la tool que " +
            "las lee (get_source_part, get_events_part, get_variables_part, get_form_layout...). " +
            "'objectName' es el padre o el nombre de la instancia. SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Objeto padre con el patrón aplicado o nombre de la instancia."),
            Optional("objectType", "string", "Tipo del objeto padre (opcional)."),
            Optional("patternName", "string", "Patrón (default WorkWithPlus; alias WW+).", "WorkWithPlus"),
            Optional("includeType", "string", "Filtra los objetos generados por tipo (WebPanel, Procedure, SDT...).")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            string includeType = GetString(parameters, "includeType");

            Log.Info($"[Sesión {session.SessionId}] Objetos generados de '{name}' (patrón '{patternName}').");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                var inst = access.FindInstance(model, def, name, type, out var parent, out error);
                if (inst == null) return ToolResult.Fail(error);

                var generated = inst.GeneratedObjects?.Where(o => o != null).ToList()
                                ?? new List<Artech.Architecture.Common.Objects.KBObject>();
                Log.Info($"[Patterns][H3] GeneratedObjects de '{inst.Name}': {generated.Count} objetos " +
                         $"(el SDK no distingue aquí los no guardados/Generate=false).");

                var templates = PatternAccess.GetTemplates(def);
                var settingsTemplates = access.GetSettingsTemplates(model, def, templates);
                string parentName = parent?.Name;

                var objects = generated
                    .Where(o => string.IsNullOrWhiteSpace(includeType) ||
                                string.Equals(PatternAccess.TypeName(o), includeType, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(o => PatternAccess.TypeName(o), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(o => GeneratedObjectInfo.Describe(o, parentName, templates, true, settingsTemplates))
                    .ToList();

                return ToolResult.Ok(new
                {
                    instance = inst.Name,
                    parent = parentName,
                    parentType = PatternAccess.TypeName(parent),
                    pattern = def.Name,
                    totalGenerated = generated.Count,
                    count = objects.Count,
                    note = "El rol se deduce por las plantillas de nombre de los settings de la KB (roleSource=settings) o, si no, de la definición (heuristic:name-template); puede haber " +
                           "candidatos). Los objetos generados se pierden/rehacen al re-aplicar el patrón: para cambios " +
                           "estructurales edita la instancia (get_pattern_instance), no el objeto generado.",
                    objects
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_generated_objects_for_instance '{name}'.", ex);
                throw;
            }
        }
    }
}
