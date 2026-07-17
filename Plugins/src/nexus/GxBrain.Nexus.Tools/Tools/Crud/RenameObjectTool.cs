using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class RenameObjectTool : KbToolBase
    {
        public override string Name => "rename_object";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Renombra un objeto en la Knowledge Base. " +
            "GeneXus actualiza automáticamente las referencias al objeto en toda la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",    "string", "Nombre actual del objeto"),
            Optional("objectType",    "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("newObjectName", "string", "Nuevo nombre del objeto (PascalCase, sin espacios)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string newName = GetString(parameters, "newObjectName");

            Log.Info($"[Sesión {session.SessionId}] Renombrando '{type}:{name}' → '{newName}'.");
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

                obj.Name = newName;
                obj.Save();
                return ToolResult.Ok(new { oldName = name, newName, objectType = type });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en rename_object '{type}:{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"renombrar '{type}:{name}' a '{newName}'", ex));
            }
        }
    }
}
