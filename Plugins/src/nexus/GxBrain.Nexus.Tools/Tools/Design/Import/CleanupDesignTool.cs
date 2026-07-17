using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Limpia los objetos generados por el importador para poder probar otra plantilla:
    /// DSOs (DSO_*), Homes (*_Home) y, con includeMaster=true, el master + sidebar (SDT/DP).
    /// Pensado para el botón "borrar" del ToolTester.
    /// </summary>
    public class CleanupDesignTool : KbToolBase
    {
        public override string Name => "cleanup_design";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Borra los objetos del importador (DSO_*, *_Home) para reimportar otra plantilla. " +
            "Con includeMaster=true borra además GxBrain_WebMasterPanel + GxBrain_SidebarItems + el DP.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("includeMaster", "boolean",
                "Si true, borra también el master page + sidebar (SDT/DP). Default false (el master es idempotente).", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            bool includeMaster = GetBool(parameters, "includeMaster", false);

            Log.Info($"[Sesión {session.SessionId}] cleanup_design includeMaster={includeMaster}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var deleted = new List<string>();
                var errors  = new List<string>();

                // Homes primero (referencian DSO/master), luego DSOs.
                DeleteWhere(model, "WebPanel", n => n.EndsWith("_Home", StringComparison.OrdinalIgnoreCase), deleted, errors);
                DeleteWhere(model, "DesignSystem", n => n.StartsWith("DSO_", StringComparison.OrdinalIgnoreCase), deleted, errors);

                if (includeMaster)
                {
                    DeleteExact(model, "WebPanel", "GxBrain_WebMasterPanel", deleted, errors);
                    DeleteExact(model, "DataProvider", "GxBrain_SidebarItemsDP", deleted, errors);
                    DeleteExact(model, "SDT", "GxBrain_SidebarItems", deleted, errors);
                }

                Log.Info($"cleanup_design: {deleted.Count} borrados, {errors.Count} errores.");
                return ToolResult.Ok(new { deletedCount = deleted.Count, deleted, errors });
            }
            catch (Exception ex)
            {
                Log.Error("Error en cleanup_design.", ex);
                throw;
            }
        }

        private void DeleteWhere(KBModel model, string type, Func<string, bool> match,
            List<string> deleted, List<string> errors)
        {
            var desc = KBObjectDescriptor.Get(type);
            if (desc == null) { errors.Add($"tipo '{type}' desconocido"); return; }
            // Snapshot (no enumerar mientras se borra).
            var targets = model.Objects.GetAll().AsEnumerable()
                .Where(o => o.Type == desc.Id && o.Name != null && match(o.Name))
                .ToList();
            foreach (var o in targets)
            {
                try { var n = o.Name; o.Delete(); deleted.Add($"{type}:{n}"); }
                catch (Exception ex) { errors.Add($"{type}:{o.Name} → {ex.Message}"); Log.Warn($"No se borró {type}:{o.Name}: {ex.Message}"); }
            }
        }

        private void DeleteExact(KBModel model, string type, string name,
            List<string> deleted, List<string> errors)
        {
            var obj = FindObject(model, name, type);
            if (obj == null) return;
            try { obj.Delete(); deleted.Add($"{type}:{name}"); }
            catch (Exception ex) { errors.Add($"{type}:{name} → {ex.Message}"); Log.Warn($"No se borró {type}:{name}: {ex.Message}"); }
        }
    }
}
