using System;
using System.Collections.Generic;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts.SDT;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Sdt
{
    public class GetSdtStructureTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "SDT" };

        public override string Name => "get_sdt_structure";

        public override string Description =>
            "Obtiene la estructura completa de un SDT: items, tipos, colecciones anidadas. " +
            "Solo aplica a SDT.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del SDT")
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Sdt;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            Log.Info($"[Sesión {session.SessionId}] Obteniendo estructura SDT '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var sdt = FindObject(model, name, "SDT") as Artech.Genexus.Common.Objects.SDT;
                if (sdt == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado en la KB.");

                var root = sdt.SDTStructure.Root as SDTLevel;
                if (root == null)
                    return ToolResult.Fail($"SDT '{name}' no tiene nivel raíz.");

                var result = BuildLevel(root);

                return ToolResult.Ok(new
                {
                    sdtName   = name,
                    itemCount = result.Count,
                    items     = result
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_sdt_structure de '{name}'.", ex);
                throw;
            }
        }

        private static List<object> BuildLevel(SDTLevel level)
        {
            var result = new List<object>();

            foreach (var i in level.Items)
            {
                var item = i as SDTItem;
                if (item != null)
                {
                    result.Add(new Dictionary<string, object>
                    {
                        ["name"]         = item.Name,
                        ["type"]         = item.Type.ToString(),
                        ["basedOnDomain"] = item.DomainBasedOn?.Name,
                        ["isCollection"] = item.IsCollection
                    });
                }
                else
                {
                    var subLevel = i as SDTLevel;
                    if (subLevel != null)
                    {
                        result.Add(new Dictionary<string, object>
                        {
                            ["name"]               = subLevel.Name,
                            ["isCollection"]       = subLevel.IsCollection,
                            ["collectionItemName"] = subLevel.CollectionItemName,
                            ["items"]              = BuildLevel(subLevel)
                        });
                    }
                }
            }

            return result;
        }
    }
}
