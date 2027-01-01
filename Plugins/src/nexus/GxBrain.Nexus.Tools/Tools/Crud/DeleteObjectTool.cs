using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Ide;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class DeleteObjectTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public DeleteObjectTool(IRecycleBinRepository recycleBin = null)
        {
            _recycleBin = recycleBin;
        }

        public override string Name => "delete_object";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Elimina permanentemente un objeto de la Knowledge Base. " +
            "El objeto se guarda en la papelera de reciclaje antes de borrarse " +
            "(si la papelera está activa) y puede restaurarse con restore_object. " +
            "Usar check_object_exists primero para confirmar que existe. " +
            "Si hay que borrar objetos que se referencian entre sí, pon sus delete_object seguidos en el mismo " +
            "plan (misma fase): se borran juntos en una sola operación.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a eliminar"),
            Optional("objectType", "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("confirm",    "boolean",
                "Debe ser true para confirmar la eliminación. false retorna error de seguridad."),
            Optional("skipRecycleBin", "boolean",
                "Uso interno (DryRun/Sentinel): true evita guardar en la papelera — para limpieza de " +
                "objetos temporales de validación, que nunca deben aparecer como borrados reales. " +
                "No usar desde el LLM/chat.", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            bool   confirm = GetBool(parameters, "confirm");
            bool   skipRecycleBin = GetBool(parameters, "skipRecycleBin");

            if (!confirm)
                return ToolResult.Fail("Eliminación no confirmada. Pasar confirm=true para proceder.");

            Log.Info($"[Sesión {session.SessionId}] Eliminando objeto '{type}:{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

                // skipRecycleBin=true: limpieza de los objetos temporales de validación (GxBTemp_), que no son
                // borrados reales y no deben llenar la papelera.
                bool recycled = !skipRecycleBin && RecycleBinBackup.Save(_recycleBin, session, obj, name, type);

                // Sin esto GeneXus deja abiertas las pestañas del objeto borrado.
                DocumentTabCloser.CloseCleanTabsOf(obj);
                obj.Delete();
                // Pestañas con cambios pendientes y de objetos borrados en cascada.
                DocumentTabCloser.CloseDeleted();
                // recycled: si es false no hay copia en la papelera de ESTE borrado — el deshacer no debe
                // restaurar (podría traer una versión anterior guardada de otro borrado del mismo objeto).
                return ToolResult.Ok(new { deleted = $"{type}:{name}", recycled });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en delete_object '{type}:{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"eliminar '{type}:{name}'", ex));
            }
        }
    }
}
