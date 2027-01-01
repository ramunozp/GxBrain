using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxGroup = Artech.Genexus.Common.Objects.Group;

namespace GxBrain.Nexus.Tools.Tools.SubtypeGroup
{
    /// <summary>Lee un SubType Group: sus subtipos con el supertipo de cada uno. Sin groupName lista los grupos de la KB.</summary>
    public class GetSubtypeGroupTool : SubtypeGroupToolBase
    {
        public override string Name => "get_subtype_group";

        public override string Description =>
            "Lee un SubType Group: lista sus subtipos y el supertipo de cada uno. Sin 'groupName' devuelve los nombres " +
            "de todos los SubType Groups de la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("groupName", "string", "Nombre del SubType Group. Vacío = listar todos.", null)
        );

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            string groupName = GetString(parameters, "groupName", null)?.Trim();
            var model = GetCurrentModel();
            if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            try
            {
                if (string.IsNullOrEmpty(groupName))
                {
                    var names = GxGroup.GetAll(model).Select(g => g.Name).Where(n => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                    return ToolResult.Ok(new { groups = names, count = names.Count });
                }

                var group = FindGroup(model, groupName);
                if (group == null)
                    return ToolResult.Fail($"SubType Group '{groupName}' no encontrado. Sin 'groupName' se listan los existentes.");
                return ToolResult.Ok(DescribeGroup(group));
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_subtype_group '{groupName}'.", ex);
                throw;
            }
        }
    }
}
