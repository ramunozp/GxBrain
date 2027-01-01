using System;
using Artech.Architecture.Common.Events;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;
using Microsoft.Practices.CompositeUI.EventBroker;

namespace GxBrain.Nexus.Plugin
{
    // Suscripciones a los eventos de guardado del SDK: miden las fases de cada Save ("[Perf] sdk-save").
    public partial class GxBrainPackage
    {
        private readonly SaveTimingRecorder _saveTiming = new SaveTimingRecorder(
            () => NLog.LogManager.GetLogger(typeof(GxBrainPackage).FullName).IsInfoEnabled,
            message => GxLogger.For<GxBrainPackage>().Info(message));

        [EventSubscription(ArchitectureEvents.BeforeSaveKBObject)]
        public void OnSdkBeforeSaveKBObject(object sender, KBObjectEventArgs args)
        {
            SkipInferredSdt(args?.KBObject);
            RecordSave(args, (key, describe) => _saveTiming.Before(key, describe));
        }

        // Dentro de una prueba que se deshace: al guardar un DataProvider, GeneXus lo especifica en otro proceso y
        // el SDT resultante quedaría grabado. Esta marca es la que usa GeneXus para no hacerlo.
        private void SkipInferredSdt(KBObject obj)
        {
            try
            {
                if (_coordinator?.IsRollbackProbeRunning == true && obj is Artech.Genexus.Common.Objects.DataProvider)
                    obj.Flags.Properties.SetPropertyValue("UpdatingInferredSDT", true);
            }
            catch (Exception ex)
            {
                GxLogger.For<GxBrainPackage>().Error("[probe_rollback] No se pudo marcar el DataProvider: se cancela su guardado.", ex);
                throw;
            }
        }

        [EventSubscription(ArchitectureEvents.SavingKBObject)]
        public void OnSdkSavingKBObject(object sender, KBObjectEventArgs args)
            => RecordSave(args, (key, describe) => _saveTiming.Saving(key, describe));

        [EventSubscription(ArchitectureEvents.AfterSaveKBObject)]
        public void OnSdkAfterSaveKBObject(object sender, KBObjectSaveEventArgs args)
            => RecordSave(args, (key, describe) => _saveTiming.After(key, describe));

        // Un fallo aquí nunca debe llegar al guardado del SDK.
        private void RecordSave(KBObjectEventArgs args, Action<object, Func<string>> record)
        {
            try
            {
                if (!_saveTiming.Enabled) return;
                KBObject obj = args?.KBObject;
                if (ReferenceEquals(obj, null)) return;
                record(obj, () => $"{obj.TypeDescriptor?.Name}:{obj.Name}");
            }
            catch (Exception ex)
            {
                GxLogger.For<GxBrainPackage>().Warn($"[Perf] No se pudo medir el guardado: {ex.Message}");
            }
        }
    }
}
