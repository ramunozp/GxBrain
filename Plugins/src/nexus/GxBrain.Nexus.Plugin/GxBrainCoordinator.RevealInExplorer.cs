using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Controls;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Plugin
{
    // Mantiene abierto en el KB Explorer el módulo/carpeta donde se está escribiendo: apenas se ejecuta cada
    // acción y al terminar cada aplicación. Nunca roba el foco ni hace fallar la aplicación.
    public partial class GxBrainCoordinator
    {
        private const int RevealRetryMs = 500;

        private readonly List<ToolCallEntry> _revealActions = new List<ToolCallEntry>();
        private List<ToolCallEntry> _lastRevealActions = new List<ToolCallEntry>();

        private void TrackForReveal(List<ToolCallEntry> actions)
        {
            if (actions == null) return;
            lock (_revealActions)
            {
                _revealActions.AddRange(actions);
                _lastRevealActions = actions.ToList();
            }
        }

        private void ResetRevealTracking()
        {
            lock (_revealActions)
            {
                _revealActions.Clear();
                _lastRevealActions = new List<ToolCallEntry>();
            }
        }

        // Aviso del motor de ejecución tras cada acción: el contenedor queda abierto desde que se crea y se ve
        // cómo se agregan los objetos.
        private void RevealWhileExecuting(ToolCallEntry action)
        {
            var target = RevealTargetSelector.Select(new[] { action });
            if (target == null || !target.IsContainer) return;
            PostReveal(target);
        }

        // Tras cada aplicación muestra el destino de ESAS acciones; al terminar la tarea (finalDeTarea), si la
        // última no dejó nada que mostrar, el de lo acumulado, y vacía la acumulación.
        private void RevealCreatedInExplorer(bool finalDeTarea = true)
        {
            try
            {
                List<ToolCallEntry> current, all;
                lock (_revealActions)
                {
                    current = _lastRevealActions.ToList();
                    all = _revealActions.ToList();
                    if (finalDeTarea) _revealActions.Clear();
                }
                var target = RevealTargetSelector.Select(current)
                             ?? (finalDeTarea ? RevealTargetSelector.Select(all) : null);
                if (target == null)
                {
                    Log.Info($"[GxBrain/Reveal] Nada que mostrar: sin creaciones ni movimientos ({current.Count} acción(es), {all.Count} acumulada(s)).");
                    return;
                }
                Log.Info($"[GxBrain/Reveal] Destino a mostrar: {Describe(target)}.");
                PostReveal(target);
            }
            catch (Exception ex) { Log.Warn("[GxBrain/Reveal] No se pudo preparar la selección en el KB Explorer: " + ex.Message); }
        }

        private static string Describe(RevealTarget target)
            => (target.IsContainer ? "contenedor '" : "objeto '") + target.Name + "'" +
               (target.ChildName == null ? "" : $" (último dentro: '{target.ChildName}')");

        // Misma cola que usa el KB Explorer para agregar sus nodos (BeginInvoke del entorno): la selección
        // queda detrás de las altas ya pendientes.
        private void PostReveal(RevealTarget target)
        {
            try
            {
                var environment = UIServices.Environment;
                if (environment != null)
                {
                    environment.BeginInvoke(() => SelectInKbExplorer(target, true));
                    return;
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain/Reveal] Sin cola de UI del IDE, se usa el despacho propio: " + ex.Message); }
            DispatchToUi(GxBrainPackage.UiSyncContext, () => SelectInKbExplorer(target, true));
        }

        private void SelectInKbExplorer(RevealTarget target, bool canRetry)
        {
            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null || !UIServices.IsModelTreeAvailable)
                {
                    Log.Info($"[GxBrain/Reveal] No se muestra {Describe(target)}: no hay KB o KB Explorer disponible.");
                    return;
                }
                var tree = UIServices.ModelTree.GetModelTree();
                if (tree == null)
                {
                    Log.Info($"[GxBrain/Reveal] No se muestra {Describe(target)}: no hay árbol del KB Explorer.");
                    return;
                }
                var failure = TryReveal(model, tree, target);
                if (failure == null) return;
                if (!canRetry)
                {
                    Log.Info($"[GxBrain/Reveal] No se muestra {Describe(target)}: {failure}.");
                    return;
                }
                Log.Info($"[GxBrain/Reveal] {Describe(target)}: {failure}. Se reintenta en {RevealRetryMs} ms.");
                var timer = new System.Windows.Forms.Timer { Interval = RevealRetryMs };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    timer.Dispose();
                    SelectInKbExplorer(target, false);
                };
                timer.Start();
            }
            catch (Exception ex) { Log.Warn($"[GxBrain/Reveal] Falló la selección de '{target.Name}': {ex.Message}"); }
        }

        // Expande el contenedor y selecciona el objeto. null = hecho; si no, el motivo.
        private string TryReveal(KBModel model, IModelTree tree, RevealTarget target)
        {
            KBObject child = null, container = null, single = null;
            if (target.IsContainer)
            {
                if (target.ChildName != null)
                    child = FindByName(model, target.ChildName, target.ChildType);
                // El padre del objeto evita confundir contenedores homónimos en ramas distintas.
                var parent = child?.Parent;
                container = parent != null && IsContainer(parent)
                            && string.Equals(parent.Name, target.Name, StringComparison.OrdinalIgnoreCase)
                    ? parent
                    : KbLookup.ByName(model, target.Name).FirstOrDefault(IsContainer);
                if (container == null) return "no se encontró el módulo/carpeta en la KB";

                if (!tree.SelectNodes(new[] { container }, true, false)) return "el árbol todavía no tiene el nodo del contenedor";
                ExpandSelected(tree, container);
                if (target.ChildName != null)
                {
                    if (child == null) return "todavía no se encontró el objeto creado dentro";
                    if (!tree.SelectNodes(new[] { child }, true, false)) return "el árbol todavía no tiene el nodo del objeto creado";
                    tree.EnsureExpanded(container.Guid);
                }
            }
            else
            {
                single = FindByName(model, target.Name, target.ObjectType);
                if (single == null) return "no se encontró el objeto en la KB";
                if (!tree.SelectNodes(new[] { single }, true, false)) return "el árbol todavía no tiene el nodo del objeto";
                if (single.Parent != null) tree.EnsureExpanded(single.Parent.Guid);
            }
            Log.Info(target.IsContainer
                ? $"[GxBrain/Reveal] Expandido '{container.Name}'" + (child == null ? "." : $", seleccionado '{child.Name}'.")
                : $"[GxBrain/Reveal] Seleccionado '{single.Name}' (expandido '{single.Parent?.Name}').");
            return null;
        }

        // EnsureExpanded(guid) usa el primer nodo registrado del objeto; SelectNode con expand actúa sobre el
        // nodo que quedó seleccionado. Se hacen ambos.
        private static void ExpandSelected(IModelTree tree, KBObject container)
        {
            var node = tree.SelectedNode;
            if (node?.Data is KBObject selected && selected.Guid == container.Guid)
                tree.SelectNode(node, true, false, true, null);
            tree.EnsureExpanded(container.Guid);
        }

        private static bool IsContainer(KBObject o)
            => o.TypeDescriptor?.Name == "Module" || o.TypeDescriptor?.Name == "Folder";

        private static KBObject FindByName(KBModel model, string name, string type)
        {
            var named = KbLookup.ByName(model, name);
            return named.FirstOrDefault(o => type != null && ActionTarget.SameSdkType(o.TypeDescriptor?.Name, type))
                   ?? named.FirstOrDefault(o => !string.Equals(o.TypeDescriptor?.Name, ActionTarget.AttributeType,
                       StringComparison.OrdinalIgnoreCase));
        }
    }
}
