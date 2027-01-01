using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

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

        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string newName = GetString(parameters, "newObjectName");
            var model = GetCurrentModel();
            var obj = model == null ? null : FindObject(model, name, type);
            if (obj == null) return null;
            var typeName = string.IsNullOrWhiteSpace(type) ? obj.TypeDescriptor?.Name ?? obj.Type.ToString() : type;
            var previousName = obj.Name;

            return new UndoState(() =>
            {
                // Tras el renombrado el objeto responde por el nombre nuevo.
                var current = FindObject(GetCurrentModel(), newName, typeName);
                if (current == null)
                    return ToolResult.Fail($"Objeto '{newName}' no encontrado: no se repuso el nombre '{previousName}'.");
                if (string.Equals(current.Name, previousName, StringComparison.Ordinal))
                    return ToolResult.Ok(new { oldName = newName, newName = previousName, restored = false });

                current.Name = previousName;
                current.Save();
                var diff = new ReadBackDiff().Add("nombre", previousName, Reread(GetCurrentModel(), current).Name).Result;
                if (diff != null)
                    return ReadBackFailed($"la restauración del nombre '{typeName}:{newName}'", diff);
                return ToolResult.Ok(new { oldName = newName, newName = previousName, restored = true });
            });
        }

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

                var previousName = obj.Name;
                obj.Name = newName;
                obj.Save();
                var diff = new ReadBackDiff().Add("nombre", newName, Reread(model, obj).Name).Result;
                if (diff != null)
                    return ReadBackFailed($"el cambio de nombre de '{type}:{name}'", diff,
                        () => { obj.Name = previousName; obj.Save(); });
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
