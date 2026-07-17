using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class MoveObjectToFolderTool : KbToolBase
    {
        public override string Name => "move_object_to_folder";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Mueve un objeto a una carpeta o módulo diferente en la KB. " +
            "El objeto mantiene su nombre y código; solo cambia su ubicación en el árbol de objetos.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string", "Nombre del objeto a mover"),
            Optional("objectType",   "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("targetFolder", "string",
                "Ruta de la carpeta o módulo destino (ej: 'Clientes', 'Modulo.SubModulo')")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name   = GetString(parameters, "objectName");
            string type   = GetString(parameters, "objectType");
            string folder = GetString(parameters, "targetFolder");

            Log.Info($"[Sesión {session.SessionId}] Moviendo '{type}:{name}' → '{folder}'.");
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

                // Buscar el módulo destino por nombre
                var targetModule = model.Objects.GetAll()
                    .Where(o => (o.TypeDescriptor?.Name == "Module" || o.TypeDescriptor?.Name == "Folder")
                             && string.Equals(o.Name, folder, StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();

                if (targetModule == null)
                    return ToolResult.Fail($"Carpeta/módulo '{folder}' no encontrado en la KB.");

                // Module → usar obj.Module; Folder → usar obj.Parent
                // El cast as Module devuelve null cuando el destino es un Folder → ArgumentNullException
                if (targetModule is Module module)
                    obj.Module = module;
                else
                    obj.Parent = targetModule;

                obj.Save();

                return ToolResult.Ok(new { objectName = name, movedTo = folder });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en move_object_to_folder '{type}:{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"mover '{type}:{name}' a '{folder}'", ex));
            }
        }
    }
}
