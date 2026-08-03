using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class GetSourcePartTool : KbToolBase
    {
        public override string Name => "get_source_part";

        public override string Description =>
            "Obtiene el código fuente (ProcedurePart) de un objeto GeneXus. " +
            "Aplica a: Procedure, DataProvider, Report, MasterPage, BC, DataView. " +
            "WebPanel, Transaction, SDT y Domain NO tienen código fuente.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string",
                "Tipo del objeto. Debe tener SourcePart. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.TypesWithSource as List<string>)
        );

        public override string RequiredPart => GxPart.Source;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithSource;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Source);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] Obteniendo código fuente de '{name}' tipo='{type}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = GetLiveKbObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                {
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                    var lateValidation = ValidatePart(type, GxPart.Source);
                    if (lateValidation != null) return lateValidation;
                }

                string source = GetSourceCode(obj);
                return ToolResult.Ok(new
                {
                    objectName = name,
                    objectType = type,
                    source     = source ?? string.Empty
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_source_part de '{type}:{name}'.", ex);
                throw;
            }
        }

        internal static string GetSourceCode(Artech.Architecture.Common.Objects.KBObject obj)
        {
            if (obj is DataProvider dp)
                return dp.DataProviderSource?.Source ?? string.Empty;

            var part = obj.Parts.Get<ProcedurePart>();
            return part?.Source ?? string.Empty;
        }
    }
}
