using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Ide;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    /// <summary>
    /// Tool interna: borra varios objetos en UNA operación del SDK, que admite las referencias entre los que se
    /// borran juntos. La usa el motor de ejecución para los delete_object consecutivos de un plan.
    /// </summary>
    public class DeleteObjectsTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public DeleteObjectsTool(IRecycleBinRepository recycleBin = null)
        {
            _recycleBin = recycleBin;
        }

        public override string Name => InternalToolNames.DeleteObjects;
        public override bool IsReadOnly => false;
        public override string Description => "Borra varios objetos en una sola operación (uso interno).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("actions", "array", "Acciones delete_object del plan")
        );

        private sealed class Target
        {
            public KBObject Object;
            public string Name;
            public string Type;
            public bool SkipRecycleBin;
            public override string ToString() => $"{Type}:{Name}";
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            var actions = parameters["actions"] as IEnumerable<ToolCallEntry>;
            if (actions == null) return ToolResult.Fail("'actions' debe ser la lista de borrados.");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            // Se resuelven todos antes de tocar nada: con uno que falte no se borra ninguno.
            var targets = new List<Target>();
            foreach (var action in actions)
            {
                var p = action.Parameters;
                string name = GetString(p, "objectName");
                string type = GetString(p, "objectType");
                if (!GetBool(p, "confirm"))
                    return ToolResult.Fail("Eliminación no confirmada. Pasar confirm=true para proceder.");
                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (targets.Any(t => t.Object.Key.Equals(obj.Key)))
                    return ToolResult.Fail($"El plan borra dos veces '{name}'.");
                targets.Add(new Target
                {
                    Object = obj,
                    Name = name,
                    Type = string.IsNullOrWhiteSpace(type) ? obj.TypeDescriptor?.Name ?? obj.Type.ToString() : type,
                    SkipRecycleBin = GetBool(p, "skipRecycleBin")
                });
            }

            Log.Info($"[Sesión {session.SessionId}] Eliminando juntos: {string.Join(", ", targets)}.");
            var outcome = GroupDelete.Run(targets,
                t => !t.SkipRecycleBin && RecycleBinBackup.Save(_recycleBin, session, t.Object, t.Name, t.Type),
                t => DocumentTabCloser.CloseCleanTabsOf(t.Object),
                list => KBObject.Delete(list.Select(t => t.Object).ToList()),
                t => KBObject.Get(model, t.Object.Key) != null,
                () => DocumentTabCloser.CloseDeleted(),
                ex => BuildSaveError($"eliminar {string.Join(", ", targets)}", ex));

            // Ok aun con error: el motor necesita saber qué llegó a borrarse para poder restaurarlo.
            return ToolResult.Ok(new
            {
                deleted = outcome.Deleted.Select(d => new
                {
                    objectName = d.Target.Name,
                    objectType = d.Target.Type,
                    recycled = d.Recycled
                }).ToList(),
                error = outcome.Error
            });
        }
    }
}
