using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class GetPatternDefinitionTool : KbToolBase
    {
        public override string Name => "get_pattern_definition";

        public override string Description =>
            "Devuelve la definición de un patrón instalado (WorkWithPlus por defecto): versión, tipos de objeto padre " +
            "permitidos y la lista de objetos que genera (id/rol, tipo, plantilla de nombre). Sirve para conocer el " +
            "contrato de nombres y roles de los objetos generados sin depender de documentación estática. SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("patternName", "string", "Patrón (default WorkWithPlus; alias WW+).", "WorkWithPlus")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string patternName = GetString(parameters, "patternName", "WorkWithPlus");
            Log.Info($"[Sesión {session.SessionId}] get_pattern_definition '{patternName}'.");
            try
            {
                var access = new PatternAccess();
                var def = access.ResolveDefinition(patternName, out var error);
                if (def == null) return ToolResult.Fail(error);

                var objects = (def.Objects ?? Enumerable.Empty<Artech.Packages.Patterns.Definition.PatternObject>())
                    .Select(o => new
                    {
                        id = o.Id,
                        type = o.TypeDescriptor?.Name,
                        namePattern = o.Name,
                        multiple = o.Multiple,
                        isGlobal = o.Global,
                        queryExpression = o.QueryExpression
                    }).ToList();

                var files = (def.Files ?? Enumerable.Empty<Artech.Packages.Patterns.Definition.PatternFile>())
                    .Select(f => new { name = f.Name, output = f.Output, multiple = f.Multiple }).ToList();

                Log.Info($"[Patterns][H1] Definición '{def.Name}' v{def.Version}: {objects.Count} objetos, {files.Count} archivos, " +
                         $"{def.ParentTypes?.Count ?? 0} tipos padre (PatternEngine.Patterns estático).");

                return ToolResult.Ok(new
                {
                    pattern = def.Name,
                    publisher = def.Publisher,
                    version = def.Version?.ToString(),
                    description = def.Description,
#if GX16
                    settingsName = (string)null,
#else
                    settingsName = def.SettingsName,
#endif
                    parentTypes = def.ParentTypes?.Select(t => t.Name).ToList(),
                    objectCount = objects.Count,
                    objects,
                    files,
                    installedPatterns = access.GetInstalledDefinitions().Select(d => d.Name).ToList(),
                    note = "namePattern usa {Parent.Name} y {Element.xxx} como marcadores; id es el rol del objeto generado."
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_pattern_definition '{patternName}'.", ex);
                throw;
            }
        }
    }
}
