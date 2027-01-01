using System;
using System.Runtime.CompilerServices;
using Artech.Architecture.Common.Events;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>
    /// Operación por lotes del SDK sobre el modelo de diseño activo: los suscriptores (p. ej. el indexador)
    /// difieren su trabajo hasta que se cierra. Sin KB activa o sin IDE no hace nada.
    /// </summary>
    internal static class SdkBatchScope
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(SdkBatchScope));

        public static IDisposable Open()
        {
            try { return OpenOnSdk(); }
            catch (Exception ex)
            {
                Log.Warn($"[SdkBatchScope] No se pudo abrir la operación por lotes: {ex.Message}");
                return null;
            }
        }

        // Aparte y sin inline: fuera del IDE (pruebas) los ensamblados de GeneXus pueden no cargar.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IDisposable OpenOnSdk()
        {
            var model = UIServices.KB?.CurrentKB?.DesignModel;
            return model == null ? null : BatchOperationManager.ScopedBatchOperation(model);
        }
    }
}
