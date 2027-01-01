using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Common;
using Artech.Udm.Framework;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Ide
{
    /// <summary>
    /// Cierra pestañas (editores) del IDE sin guardar, en el hilo de UI. Ningún método lanza
    /// excepción: cerrar pestañas nunca debe bloquear un borrado.
    /// </summary>
    public static class DocumentTabCloser
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(DocumentTabCloser));
        private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(10);

        // Valor de DocumentManager.IN_MEMORY_DOC (Artech.Core.UI, ensamblado no referenciado).
        private const string InMemoryDocProperty = "InMemory";

        /// <summary>
        /// Antes de borrar: cierra las pestañas SIN cambios pendientes del objeto. Las que tienen cambios
        /// se cierran después (CloseDeleted), para no perderlos si GeneXus rechaza el borrado.
        /// </summary>
        public static List<string> CloseCleanTabsOf(KBObject target)
        {
            return Close($"pestañas de '{target?.Name}'", (manager, obj) =>
            {
                if (target == null || !obj.Key.Equals(target.Key) || obj.Model.Id != target.Model.Id) return false;
                return !(manager.IsOpenDocument(obj, out IGxDocument doc) && doc != null && doc.Dirty);
            });
        }

        /// <summary>Cierra todas las pestañas cuyo objeto ya no existe en la KB. Devuelve "Tipo:Nombre".</summary>
        public static List<string> CloseDeleted()
        {
            return Close("pestañas de objetos borrados", (manager, obj) =>
            {
                bool isNew = obj.Mode == Mode.Inserted || obj.Key.Id == 0;
                bool inMemory = obj[InMemoryDocProperty] != null;
                bool markedDeleted = obj.Mode == Mode.Deleted;
                bool exists = isNew || inMemory || markedDeleted || KBObject.Get(obj.Model, obj.Key) != null;
                return DeletedEditorPolicy.IsStale(isNew, inMemory, markedDeleted, exists);
            });
        }

        private static List<string> Close(string what, Func<IDocumentManagerService, KBObject, bool> mustClose)
        {
            var closed = new List<string>();
            try
            {
                if (!UIServices.IsDocumentManagerAvailable) return closed;
                RunOnUi(what, () =>
                {
                    var manager = UIServices.DocumentManager;
                    // Copia: cerrar modifica la colección de documentos abiertos.
                    var opened = manager.OpenedDocuments()?.Where(o => o != null).ToList();
                    if (opened == null) return;
                    foreach (var obj in opened)
                        CloseOne(manager, obj, mustClose, closed);
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudieron cerrar {what}: {ex.Message}");
            }
            return closed;
        }

        private static void CloseOne(IDocumentManagerService manager, KBObject obj,
            Func<IDocumentManagerService, KBObject, bool> mustClose, List<string> closed)
        {
            try
            {
                if (!mustClose(manager, obj)) return;
                var label = $"{obj.TypeDescriptor?.Name}:{obj.Name}";
                try
                {
                    manager.CloseDocument(obj, true);
                }
                catch (InvalidOperationException ex)
                {
                    // El SDK recorre las vistas mientras las cierra; si eso corta el recorrido, se reintenta.
                    Log.Warn($"Cierre de '{label}' interrumpido, se reintenta: {ex.Message}");
                    manager.CloseDocument(obj, true);
                }

                if (manager.IsOpenDocument(obj))
                    Log.Warn($"La pestaña de '{label}' sigue abierta.");
                else
                    closed.Add(label);
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo cerrar la pestaña de '{obj.Name}': {ex.Message}");
            }
        }

        // Con espera acotada (BeginInvoke) para no quedar bloqueado si el hilo de UI está esperando
        // a la tool. Si vence el plazo, la acción pendiente se cancela.
        private static void RunOnUi(string what, Action action)
        {
            var environment = UIServices.Environment;
            if (environment == null || !environment.InvokeRequired)
            {
                action();
                return;
            }

            var done = new ManualResetEventSlim(false);
            int state = 0; // 0 pendiente, 1 en ejecución, 2 cancelada
            environment.BeginInvoke(() =>
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                try { action(); }
                catch (Exception ex) { Log.Warn($"Error en el hilo de UI al cerrar {what}: {ex.Message}"); }
                finally { done.Set(); }
            });

            // Sin Dispose: la acción encolada puede llamar Set después del plazo.
            if (done.Wait(UiTimeout)) return;
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                Log.Warn($"El hilo de UI no respondió; no se cerraron {what}.");
            else
                done.Wait(UiTimeout);
        }
    }
}
