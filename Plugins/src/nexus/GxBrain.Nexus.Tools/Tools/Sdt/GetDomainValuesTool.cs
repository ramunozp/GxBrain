using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;

namespace GxBrain.Nexus.Tools.Tools.Sdt
{
    public class GetDomainValuesTool : KbToolBase
    {
        public override string Name => "get_domain_values";

        public override string Description =>
            "Obtiene información de un Domain GeneXus: tipo base, longitud y valores enumerados si los tiene. " +
            "Solo aplica al tipo de objeto Domain.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del Domain, con o sin módulo")
        );

        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "Domain" };

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            Log.Info($"[Sesión {session.SessionId}] Obteniendo valores de Domain '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var domain = AttributeProperties.FindDomain(model, name);

                if (domain == null)
                    return ToolResult.Fail($"Domain '{name}' no encontrado en la KB.");

                return ToolResult.Ok(new
                {
                    domainName  = name,
                    description = domain.Description,
                    dataType    = domain.Type.ToString(),
                    length      = domain.Length,
                    decimals    = domain.Decimals,
                    signed      = domain.Signed,
                    enumValues  = domain.GetPropertyValue<EnumValues>("IDEnumDefinedValues")?.Values
                        .Select(v => new { name = v.Name, value = v.Value, description = v.Description })
                        .ToList()
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_domain_values de '{name}'.", ex);
                throw;
            }
        }
    }
}
