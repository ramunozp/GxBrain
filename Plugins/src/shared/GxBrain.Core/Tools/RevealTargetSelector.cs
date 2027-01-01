using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Qué mostrar en el árbol de la KB tras aplicar: un contenedor (módulo o carpeta) o, si no hay, un objeto.
    /// </summary>
    public sealed class RevealTarget
    {
        public RevealTarget(string name, string objectType, bool isContainer,
            string childName = null, string childType = null)
        {
            ChildName = childName;
            ChildType = childType;
            Name = name;
            ObjectType = objectType;
            IsContainer = isContainer;
        }

        public string Name { get; }
        /// <summary>Tipo del objeto; null si es un destino de movimiento (puede ser Module o Folder).</summary>
        public string ObjectType { get; }
        public bool IsContainer { get; }
        /// <summary>Último objeto creado (o movido) dentro del contenedor; null si no hay.</summary>
        public string ChildName { get; }
        public string ChildType { get; }
    }

    /// <summary>
    /// Elige el destino a mostrar a partir de las acciones aplicadas, en orden: 1) la carpeta/módulo destino
    /// más usado al crear o mover (primero entre los objetos creados), 2) el módulo (o carpeta) creado, 3) el primer
    /// objeto creado. Sin creaciones ni movimientos no hay nada que mostrar.
    /// </summary>
    public static class RevealTargetSelector
    {
        private const string ModuleType = "Module";
        private const string FolderType = "Folder";

        private sealed class Item
        {
            public string Name;
            public string Type;
        }

        public static RevealTarget Select(IEnumerable<ToolCallEntry> actions)
        {
            if (actions == null) return null;
            var created = new List<Item>();
            var moves = new List<KeyValuePair<string, string>>(); // objeto -> destino

            foreach (var a in actions)
            {
                var name = ActionTarget.NameOf(a);
                if (name == null) continue;
                var tool = ToolNameNormalizer.Normalize(a.Tool);

                if (ActionTarget.CreatesObject(a))
                {
                    created.RemoveAll(i => Same(i.Name, name) && Same(i.Type, ActionTarget.TypeOf(a)));
                    created.Add(new Item { Name = name, Type = ActionTarget.TypeOf(a) });
                    // Creado directamente en un módulo/carpeta: cuenta como destino, igual que un movimiento.
                    var destination = ContainerPath.DestinationOf(a);
                    if (destination != null && !ContainerPath.IsRoot(destination))
                    {
                        moves.RemoveAll(m => Same(m.Key, name));
                        moves.Add(new KeyValuePair<string, string>(name, ContainerPath.Leaf(destination)));
                    }
                }
                else if (Same(tool, "move_object_to_folder"))
                {
                    var target = ContainerPath.Leaf(Parameter(a, "targetFolder"));
                    if (target == null) continue;
                    moves.RemoveAll(m => Same(m.Key, name));
                    moves.Add(new KeyValuePair<string, string>(name, target));
                }
                else if (Same(tool, "delete_object"))
                {
                    var type = ActionTarget.TypeOf(a);
                    created.RemoveAll(i => Same(i.Name, name) && (type == null || Same(i.Type, type)));
                    moves.RemoveAll(m => Same(m.Key, name) || Same(m.Value, name));
                }
                else if (Same(tool, "rename_object"))
                {
                    var renamed = Parameter(a, "newObjectName");
                    if (renamed == null) continue;
                    var type = ActionTarget.TypeOf(a);
                    foreach (var item in created.Where(i => Same(i.Name, name) && (type == null || Same(i.Type, type))))
                        item.Name = renamed;
                    for (int i = 0; i < moves.Count; i++)
                        moves[i] = new KeyValuePair<string, string>(
                            Same(moves[i].Key, name) ? renamed : moves[i].Key,
                            Same(moves[i].Value, name) ? renamed : moves[i].Value);
                }
            }

            if (moves.Count > 0)
            {
                var ofCreated = moves.Where(m => created.Any(c => Same(c.Name, m.Key))).ToList();
                // GroupBy conserva el orden de aparición y OrderByDescending es estable: el empate va al primero.
                var pool = ofCreated.Count > 0 ? ofCreated : moves;
                var target = pool
                    .GroupBy(m => m.Value, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count())
                    .First().Key;
                // El último colocado en ese destino; los atributos no aparecen dentro de un módulo/carpeta.
                var child = pool.LastOrDefault(m => Same(m.Value, target)
                    && !created.Any(c => Same(c.Name, m.Key) && Same(c.Type, ActionTarget.AttributeType))).Key;
                return new RevealTarget(target, null, true, child,
                    child == null ? null : created.LastOrDefault(c => Same(c.Name, child))?.Type);
            }

            var container = created.FirstOrDefault(i => Same(i.Type, ModuleType))
                            ?? created.FirstOrDefault(i => Same(i.Type, FolderType));
            if (container != null) return new RevealTarget(container.Name, container.Type, true);

            return created.Count > 0 ? new RevealTarget(created[0].Name, created[0].Type, false) : null;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Parameter(ToolCallEntry action, string key)
            => action.Parameters != null && action.Parameters.TryGetValue(key, out var v)
               && !string.IsNullOrWhiteSpace(v?.ToString())
                ? v.ToString().Trim()
                : null;
    }
}
