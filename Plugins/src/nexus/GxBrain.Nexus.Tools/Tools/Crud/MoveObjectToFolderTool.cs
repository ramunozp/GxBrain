using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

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

        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            var model = GetCurrentModel();
            var obj = model == null ? null : FindObject(model, name, type);
            if (obj == null) return null;
            // Contenedor previo: la carpeta si la hay, si no el módulo (mismo criterio que ContainerPlacement.Assign).
            Artech.Architecture.Common.Objects.KBObject previous = obj.Parent ?? obj.Module;
            if (previous == null) return null;
            var typeName = string.IsNullOrWhiteSpace(type) ? obj.TypeDescriptor?.Name ?? obj.Type.ToString() : type;

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, typeName);
                if (current == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado: no se repuso su carpeta.");

                ContainerPlacement.Assign(current, previous);
                current.Save();
                var saved = Reread(GetCurrentModel(), current);
                var container = previous is Artech.Architecture.Common.Objects.Module ? saved.Module : saved.Parent;
                if (container?.Guid != previous.Guid)
                    return ReadBackFailed($"la restauración de la carpeta de '{typeName}:{name}'",
                        $"se pidió el contenedor anterior y quedó en '{container?.Name}'");
                return ToolResult.Ok(new { objectName = name, restored = true });
            });
        }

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

                // Nombre o ruta 'Modulo.SubModulo'
                var error = ContainerPlacement.Resolve(model,
                    new Dictionary<string, object> { ["targetFolder"] = folder }, out var targetModule);
                if (error != null)
                    return ToolResult.Fail(error);
                if (targetModule == null)
                    return ToolResult.Fail("Falta la carpeta o módulo destino.");

                // El SDK ignora en silencio un Parent descendiente del propio objeto.
                if (targetModule.Guid == obj.Guid || obj.IsDescendant(targetModule))
                    return ToolResult.Fail($"No se puede mover '{name}' a '{folder}': es el mismo objeto o está dentro de él.");

                ContainerPlacement.Assign(obj, targetModule);
                obj.Save();
                var saved = Reread(model, obj);
                var container = targetModule is Artech.Architecture.Common.Objects.Module ? saved.Module : saved.Parent;
                if (container?.Guid != targetModule.Guid)
                    return ReadBackFailed($"el movimiento de '{type}:{name}'",
                        $"se pidió '{folder}' y quedó en '{container?.Name}'");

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
