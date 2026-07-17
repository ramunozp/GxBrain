using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class GetObjectContextTool : KbToolBase
    {
        public override string Name => "get_object_context";

        public override string Description =>
            "Obtiene el contexto completo de un objeto GeneXus: tipo, Parts disponibles, " +
            "descripción y propiedades clave. Usar como primer llamado al interactuar con un objeto nuevo.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto GeneXus"),
            Optional("objectType", "string",
                "Tipo del objeto. Si se omite, se infiere desde la KB.")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] Obteniendo contexto de '{type ?? "?"}:{name}'.");
            try
            {
                // Si el tipo se provee, construimos contexto desde el registry sin acceder la KB
                if (!string.IsNullOrWhiteSpace(type))
                {
                    var parts = KbObjectPartRegistry.GetParts(type);
                    return ToolResult.Ok(new
                    {
                        objectName       = name,
                        objectType       = type,
                        availableParts   = parts,
                        hasSourcePart    = KbObjectPartRegistry.HasPart(type, GxPart.Source),
                        hasEventsPart    = KbObjectPartRegistry.HasPart(type, GxPart.Events),
                        hasRulesPart     = KbObjectPartRegistry.HasPart(type, GxPart.Rules),
                        hasVariablesPart = KbObjectPartRegistry.HasPart(type, GxPart.Variables),
                        hasTablePart     = KbObjectPartRegistry.HasPart(type, GxPart.Table),
                        hasSdtPart       = KbObjectPartRegistry.HasPart(type, GxPart.Sdt)
                    });
                }

                // Sin tipo: inferir desde la KB
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, null);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                var resolvedType = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                var availableParts2 = KbObjectPartRegistry.GetParts(resolvedType);

                return ToolResult.Ok(new
                {
                    objectName       = name,
                    objectType       = resolvedType,
                    description      = obj.Description,
                    module           = obj.Module?.Name,
                    availableParts   = availableParts2,
                    hasSourcePart    = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Source),
                    hasEventsPart    = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Events),
                    hasRulesPart     = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Rules),
                    hasVariablesPart = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Variables),
                    hasTablePart     = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Table),
                    hasSdtPart       = KbObjectPartRegistry.HasPart(resolvedType, GxPart.Sdt)
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_object_context para '{name}'.", ex);
                throw;
            }
        }
    }
}
