using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.RecycleBin;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Limpia los objetos generados por el importador para poder probar otra plantilla:
    /// DSOs y Homes marcados por él y, con includeMaster=true, el master + sidebar (SDT/DP).
    /// Borra con delete_object, así cada objeto queda respaldado en la papelera.
    /// </summary>
    public class CleanupDesignTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public CleanupDesignTool(IRecycleBinRepository recycleBin = null)
        {
            _recycleBin = recycleBin;
        }

        public override string Name => "cleanup_design";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Borra los objetos creados por el importador (DSO_* y *_Home generados por GxBrain) para " +
            "reimportar otra plantilla; los objetos con esos nombres que no creó el importador se conservan. " +
            "Con includeMaster=true borra además GxBrain_WebMasterPanel + GxBrain_SidebarItems + el DP. " +
            "Cada objeto se guarda en la papelera (si está activa). Requiere confirm=true.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("confirm", "boolean",
                "Debe ser true, y solo con pedido explícito del usuario de borrar los objetos del importador."),
            Optional("includeMaster", "boolean",
                "Si true, borra también el master page + sidebar (SDT/DP). Default false (el master es idempotente).", false)
        );

        // Deshacer: restaura desde la papelera los objetos que la limpieza borró (los que estaban al capturar
        // y hoy no existen). Usa la misma selección que ExecuteCore. Sin papelera no hay qué restaurar.
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            bool includeMaster = GetBool(parameters, "includeMaster", false);
            var model = GetCurrentModel();
            if (model == null) return null;

            var targets = new List<(string Type, string Name)>();
            AddImportedTargets(model, "WebPanel", "_Home", ImporterMarkers.IsImportedHome, targets);
            AddImportedTargets(model, "DesignSystem", "DSO_", ImporterMarkers.IsImportedDso, targets);
            if (includeMaster)
            {
                foreach (var (type, name) in new[]
                {
                    ("WebPanel", "GxBrain_WebMasterPanel"),
                    ("DataProvider", "GxBrain_SidebarItemsDP"),
                    ("SDT", "GxBrain_SidebarItems")
                })
                    if (FindObject(model, name, type) != null) targets.Add((type, name));
            }

            return new UndoState(() =>
            {
                var errors = new List<string>();
                var restored = new List<string>();
                foreach (var target in targets)
                {
                    if (FindObject(GetCurrentModel(), target.Name, target.Type) != null) continue;
                    var result = new RestoreObjectTool(_recycleBin).Execute(session, new Dictionary<string, object>
                        { { "objectName", target.Name }, { "objectType", target.Type } });
                    if (result.Success) restored.Add($"{target.Type}:{target.Name}");
                    else errors.Add($"{target.Type}:{target.Name} → {result.Error}");
                }
                if (errors.Count > 0)
                    return ToolResult.Fail($"No se restauraron todos los objetos de la limpieza: {string.Join("; ", errors)}");
                return ToolResult.Ok(new { restoredCount = restored.Count, restored });
            });
        }

        // Mismo criterio que DeleteImported: candidatos por nombre que además el importador marcó como suyos.
        private static void AddImportedTargets(KBModel model, string type, string nameMark,
            Func<string, string, bool> isImported, List<(string Type, string Name)> targets)
        {
            var desc = KBObjectDescriptor.Get(type);
            if (desc == null) return;
            foreach (var o in model.Objects.GetAll().AsEnumerable()
                .Where(o => o.Type == desc.Id && o.Name != null
                         && o.Name.IndexOf(nameMark, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(o => new { o.Name, o.Description })
                .ToList())
                if (isImported(o.Name, o.Description)) targets.Add((type, o.Name));
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            bool includeMaster = GetBool(parameters, "includeMaster", false);
            if (!GetBool(parameters, "confirm"))
                return ToolResult.Fail("Limpieza no confirmada. Pasar confirm=true para proceder.");

            Log.Info($"[Sesión {session.SessionId}] cleanup_design includeMaster={includeMaster}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var deleted = new List<string>();
                var errors  = new List<string>();
                var kept    = new List<string>();

                // Homes primero (referencian DSO/master), luego DSOs.
                DeleteImported(session, model, "WebPanel", "_Home", ImporterMarkers.IsImportedHome, deleted, errors, kept);
                DeleteImported(session, model, "DesignSystem", "DSO_", ImporterMarkers.IsImportedDso, deleted, errors, kept);

                if (includeMaster)
                {
                    DeleteExact(session, model, "WebPanel", "GxBrain_WebMasterPanel", deleted, errors);
                    DeleteExact(session, model, "DataProvider", "GxBrain_SidebarItemsDP", deleted, errors);
                    DeleteExact(session, model, "SDT", "GxBrain_SidebarItems", deleted, errors);
                }

                Log.Info($"cleanup_design: {deleted.Count} borrados, {errors.Count} errores, {kept.Count} conservados.");
                return ToolResult.Ok(new { deletedCount = deleted.Count, deleted, errors, keptNotImported = kept });
            }
            catch (Exception ex)
            {
                Log.Error("Error en cleanup_design.", ex);
                return ToolResult.Fail(BuildSaveError("limpiar los objetos del importador", ex));
            }
        }

        private void DeleteImported(SessionContext session, KBModel model, string type, string nameMark,
            Func<string, string, bool> isImported, List<string> deleted, List<string> errors, List<string> kept)
        {
            var desc = KBObjectDescriptor.Get(type);
            if (desc == null) { errors.Add($"tipo '{type}' desconocido"); return; }
            // Snapshot (no enumerar mientras se borra).
            var candidates = model.Objects.GetAll().AsEnumerable()
                .Where(o => o.Type == desc.Id && o.Name != null
                         && o.Name.IndexOf(nameMark, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(o => new { o.Name, o.Description })
                .ToList();
            foreach (var c in candidates)
            {
                if (isImported(c.Name, c.Description))
                    DeleteExact(session, model, type, c.Name, deleted, errors);
                else
                    kept.Add($"{type}:{c.Name}");
            }
        }

        private void DeleteExact(SessionContext session, KBModel model, string type, string name,
            List<string> deleted, List<string> errors)
        {
            if (FindObject(model, name, type) == null) return;
            var result = new DeleteObjectTool(_recycleBin).Execute(session, new Dictionary<string, object>
                { { "objectName", name }, { "objectType", type }, { "confirm", true } });
            if (result.Success)
                deleted.Add($"{type}:{name}");
            else
                errors.Add($"{type}:{name} → {result.Error}");
        }
    }
}
