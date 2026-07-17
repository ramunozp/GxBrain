using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Sdt
{
    public class GetSdtItemsTool : KbToolBase
    {
        public override string Name => "get_sdt_items";

        public override string Description =>
            "Lista los items de primer nivel de un SDT. " +
            "Para la jerarquía completa, usar get_sdt_structure.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del SDT")
        );

        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "SDT" };

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            Log.Info($"[Sesión {session.SessionId}] Listando items de SDT '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var sdt = FindObject(model, name, "SDT") as Artech.Genexus.Common.Objects.SDT;
                if (sdt == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado en la KB.");

                var items = new List<object>();
                foreach (var i in sdt.SDTStructure.Root.Items)
                    items.Add(new { name = i.Name });

                return ToolResult.Ok(new { sdtName = name, count = items.Count, items });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_sdt_items de '{name}'.", ex);
                throw;
            }
        }
    }
}
