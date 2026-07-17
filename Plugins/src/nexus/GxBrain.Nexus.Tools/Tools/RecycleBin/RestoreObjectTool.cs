using System;
using System.Collections.Generic;
using System.IO;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Xpz;

namespace GxBrain.Nexus.Tools.Tools.RecycleBin
{
    public class RestoreObjectTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public RestoreObjectTool(IRecycleBinRepository recycleBin)
        {
            _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
        }

        public override string Name => "restore_object";
        public override bool IsReadOnly => false;
        public override string Description =>
            "Restaura un objeto desde la papelera de reciclaje a la KB. " +
            "Si el objeto ya existe en la KB, lo sobreescribe. " +
            "Restaura la versión eliminada más recientemente.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a restaurar"),
            Required("objectType", "string", "Tipo del objeto")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] restore_object: '{type}:{name}'.");

            var entry = _recycleBin.GetForRestore(session.KbPath, name, type);
            if (entry == null)
                return ToolResult.Fail(
                    $"'{type}:{name}' no encontrado en la papelera de reciclaje de esta KB.");

            var kb = UIServices.KB?.CurrentKB;
            if (kb == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            string tempPath = null;
            try
            {
                var bytes = Convert.FromBase64String(entry.XpzBase64);
                tempPath = Path.Combine(
                    Path.GetTempPath(),
                    $"gxbrain_restore_{Guid.NewGuid():N}.xpz");
                File.WriteAllBytes(tempPath, bytes);

                var importer = XpzServiceAccessor.CreateImporter(kb, tempPath, overwrite: true);
                if (importer == null)
                    return ToolResult.Fail("No se pudo obtener el servicio de importación del SDK.");

                XpzServiceAccessor.Import(importer);
                _recycleBin.MarkRestored(entry.Id);

                Log.Info($"restore_object: '{type}:{name}' restaurado exitosamente.");
                return ToolResult.Ok(new
                {
                    restored   = true,
                    objectName = name,
                    objectType = type,
                    deletedAt  = entry.DeletedAt.ToString("yyyy-MM-dd HH:mm:ss")
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en restore_object '{type}:{name}'.", ex);
                throw;
            }
            finally
            {
                try { if (tempPath != null && File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* best-effort */ }
            }
        }
    }
}
