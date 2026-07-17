using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Udm.Framework.References;
using GxBrain.Cortex.Context;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Implementación de <see cref="IKbReader"/>: lee la KB activa (vía SDK) y arma los
    /// <see cref="KbObjectInfo"/> que consume cortex. Patrón de referencias verificado en ExportRefsXpzTool.
    /// Las referencias se deduplican y se filtran las estructurales (Module/Folder/Category) y la propia.
    ///
    /// Costos: GetReferences() + Objects.Get() tocan la BD de la KB. Para no congelar el IDE:
    /// (a) las referencias solo se calculan para objetos del Root Module — los módulos instalados
    /// (GeneXus, Unanimo, ...) no las necesitan en el contexto y son ~90% de la KB; (b) el trabajo
    /// se puede repartir en lotes vía <see cref="ReadAll(Action{Action}, int)"/> para que el hilo
    /// de UI procese mensajes entre lote y lote (ver UiKbReader).
    /// </summary>
    public sealed class KbReader : IKbReader
    {
        private const int DefaultBatchSize = 50;

        // Tipos derivados que NO son objetos de negocio: la Table se autogenera de la Transaction
        // (homónima) y, si entra al inventario, tapa a la Transaction al detectar el objeto en foco.
        private static readonly HashSet<string> ExcludedObjectTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Table" };

        // Tipos que NO representan llamadas objeto-a-objeto: se filtran de las referencias
        // (los atributos van en la estructura; las tablas/módulos/carpetas no son "llamadas").
        private static readonly HashSet<string> NonCallReferenceTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Module", "Folder", "Category", "Table", "Attribute" };

        public IReadOnlyList<KbObjectInfo> ReadAll() => ReadAll(runOnUi: null);

        /// <summary>
        /// Lee la KB en lotes. Si <paramref name="runOnUi"/> no es null, cada lote se ejecuta
        /// a través de ese marshaller (Send al hilo de UI) y entre lotes el hilo llamador cede,
        /// dejando que la UI despache sus mensajes — así el IDE no se congela durante el build.
        /// </summary>
        public IReadOnlyList<KbObjectInfo> ReadAll(Action<Action> runOnUi, int batchSize = DefaultBatchSize)
        {
            if (batchSize <= 0) batchSize = DefaultBatchSize;
            void Run(Action work) { if (runOnUi != null) runOnUi(work); else work(); }

            // Paso 1 (corto, en UI): snapshot del inventario de objetos.
            List<KBObject> all = null;
            Guid rootModuleKey = Guid.Empty;
            Run(() =>
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null) { all = new List<KBObject>(); return; }
                all = model.Objects.GetAll().ToList();
                var root = Artech.Architecture.Common.Objects.Module.GetRoot(model);
                rootModuleKey = root?.Guid ?? Guid.Empty;
            });
            if (all == null || all.Count == 0) return new List<KbObjectInfo>();

            // Paso 2 (en lotes): armar los KbObjectInfo. Solo los objetos del Root Module
            // pagan GetReferences(); el resto (módulos instalados) entra sin referencias.
            var result = new List<KbObjectInfo>(all.Count);
            for (int i = 0; i < all.Count; i += batchSize)
            {
                int from = i, to = Math.Min(i + batchSize, all.Count);
                Run(() =>
                {
                    var model = UIServices.KB?.CurrentKB?.DesignModel;
                    if (model == null) return;
                    for (int j = from; j < to; j++)
                        AppendObjectInfo(model, all[j], rootModuleKey, result);
                });
                // Ceder entre lotes: con Send, el pump de la UI atiende input pendiente
                // igual, pero este respiro evita saturar la cola con Sends consecutivos.
                if (runOnUi != null && to < all.Count)
                    System.Threading.Thread.Sleep(10);
            }
            return result;
        }

        private static void AppendObjectInfo(KBModel model, KBObject obj, Guid rootModuleKey,
            List<KbObjectInfo> result)
        {
            var type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
            if (ExcludedObjectTypes.Contains(type)) return;   // saltar tablas derivadas

            bool isUserSpace = obj.Module == null
                || rootModuleKey == Guid.Empty
                || obj.Module.Guid == rootModuleKey;

            var refs = new List<string>();
            if (isUserSpace)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (EntityReference r in obj.GetReferences())
                {
                    var target = model.Objects.Get(r.To);
                    if (target == null) continue;

                    var tname = target.Name;
                    if (string.IsNullOrEmpty(tname)) continue;
                    if (string.Equals(tname, obj.Name, StringComparison.OrdinalIgnoreCase)) continue;   // self
                    if (NonCallReferenceTypes.Contains(target.TypeDescriptor?.Name)) continue;          // attr/table/módulo/...
                    if (seen.Add(tname)) refs.Add(tname);                                               // dedup
                }
            }

            result.Add(new KbObjectInfo(obj.Name, type, obj.Module?.Name, refs));
        }
    }
}
