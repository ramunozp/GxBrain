using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Controls;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// El KB Explorer agrega nodos al guardar aunque haya lote: tras deshacer hay que recargarlo y comprobar
    /// que no queden nodos de objetos inexistentes ni repetidos. Solo hilo de la interfaz.
    /// </summary>
    public static class KbTreeCheck
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(KbTreeCheck));
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Recarga el árbol; ModelTree.Reload conserva lo expandido y la selección.</summary>
        public static void Reload()
        {
            try
            {
                var tree = Tree();
                if (tree == null) return;
                var reload = tree.GetType().GetMethod("Reload", Any, null, Type.EmptyTypes, null);
                if (reload == null) Log.Warn("[arbol] El KB Explorer no tiene Reload: puede mostrar nodos deshechos.");
                else reload.Invoke(tree, null);
            }
            catch (Exception ex) { Log.Warn($"[arbol] No se pudo recargar el KB Explorer: {ex.Message}"); }
        }

        /// <summary>Lo que no se pueda leer queda como fallo de la foto.</summary>
        public static void Read(KBModel model, KbSnapshot snapshot)
        {
            try
            {
                var tree = Tree();
                if (tree == null) return;
                var view = tree.GetType().GetField("treeMdl", Any)?.GetValue(tree)
                           ?? throw new InvalidOperationException("no se encontró el control del árbol");
                var entries = new List<TreeEntry>();
                Walk(model, Get(view, "Nodes"), "", entries);
                snapshot.Failures.AddRange(TreeProblems.Find(entries));
            }
            catch (Exception ex)
            {
                Log.Warn($"[arbol] No se pudo leer el KB Explorer: {ex.Message}");
                snapshot.Failures.Add("Árbol: no se pudo leer: " + ex.Message);
            }
        }

        private static object Tree()
            => UIServices.IsModelTreeAvailable ? (object)UIServices.ModelTree.GetModelTree() : null;

        private static object Get(object target, string property)
        {
            // Puede haber propiedades ocultadas con "new": vale la del tipo más derivado.
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var p = type.GetProperty(property, Any | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target);
            }
            throw new InvalidOperationException($"{target.GetType().Name} no tiene '{property}'");
        }

        private static void Walk(KBModel model, object nodes, string parent, List<TreeEntry> entries)
        {
            int i = 0;
            foreach (var node in (IEnumerable)nodes)
            {
                var tag = Get(node, "Tag") as IModelTreeNode;
                if (tag?.Data is KBObject obj)
                {
                    var current = model.Objects.Get(obj.Key);
                    entries.Add(new TreeEntry
                    {
                        Parent = parent, Guid = obj.Guid, Name = obj.Name,
                        Exists = current != null && current.Guid == obj.Guid
                    });
                }
                Walk(model, Get(node, "Nodes"), parent + "." + i++, entries);
            }
        }
    }
}
