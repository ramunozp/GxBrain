using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    /// <summary>
    /// Retorna las Parts SDK disponibles para un tipo de objeto GeneXus.
    /// No requiere acceso a la KB; usa el registry estático.
    /// Permite al LLM saber qué tools de Parts puede invocar para un objeto.
    /// </summary>
    public class GetAvailablePartsTool : KbToolBase
    {
        public override string Name => "get_available_parts";

        public override string Description =>
            "Retorna las Parts del SDK disponibles para un tipo de objeto GeneXus " +
            "(ej: Procedure → SourcePart, RulesPart, VariablesPart). " +
            "No requiere acceso a la KB. Usar para saber qué get_*_part tools son válidas.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectType", "string",
                "Tipo del objeto GeneXus (Transaction, Procedure, WebPanel, SDT, etc.)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string type = GetString(parameters, "objectType");
            Log.Info($"[Sesión {session.SessionId}] Parts disponibles para tipo '{type}'.");
            try
            {
                if (!KbObjectPartRegistry.IsKnownType(type))
                    return ToolResult.Fail($"Tipo desconocido: '{type}'. " +
                        $"Tipos conocidos: {string.Join(", ", KbObjectPartRegistry.AllTypes)}.");

                var parts = KbObjectPartRegistry.GetParts(type);

                return ToolResult.Ok(new
                {
                    objectType      = type,
                    availableParts  = parts,
                    count           = parts.Count,
                    hasCodeParts    = parts.Count > 0,
                    supportsSource  = KbObjectPartRegistry.HasPart(type, GxPart.Source),
                    supportsEvents  = KbObjectPartRegistry.HasPart(type, GxPart.Events),
                    supportsRules   = KbObjectPartRegistry.HasPart(type, GxPart.Rules),
                    supportsVars    = KbObjectPartRegistry.HasPart(type, GxPart.Variables),
                    supportsTable   = KbObjectPartRegistry.HasPart(type, GxPart.Table),
                    supportsSdt     = KbObjectPartRegistry.HasPart(type, GxPart.Sdt)
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_available_parts para '{type}'.", ex);
                throw;
            }
        }
    }
}
