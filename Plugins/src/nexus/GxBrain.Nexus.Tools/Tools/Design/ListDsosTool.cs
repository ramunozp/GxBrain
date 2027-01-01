using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Lista los Design System Objects (DSO) existentes en la KB (el objeto moderno, no Theme).</summary>
    public class ListDsosTool : KbToolBase
    {
        public override string Name => "list_dsos";
        public override string Description =>
            "Lista los Design System Objects (DSO) de la KB: nombre. " +
            "El DSO es el objeto moderno de estilos (reemplaza al Theme obsoleto).";
        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");
                var names = DesignSystem.GetAll(model).Select(d => d.Name).OrderBy(n => n).ToList();
                return ToolResult.Ok(new { count = names.Count, dsos = names });
            }
            catch (Exception ex) { Log.Error("Error en list_dsos.", ex); throw; }
#endif
        }
    }
}
