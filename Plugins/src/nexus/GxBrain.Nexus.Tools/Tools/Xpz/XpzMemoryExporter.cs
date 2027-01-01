using System;
using System.IO;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    /// <summary>
    /// Exporta un KBObject a un XPZ en Base64 para la papelera de reciclaje, pasando por un archivo de
    /// trabajo en la carpeta de GxBrain de la KB (nunca en los temporales del sistema).
    /// </summary>
    internal static class XpzMemoryExporter
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(XpzMemoryExporter));

        internal static string ExportToBase64(KnowledgeBase kb, KBObject obj, string workDir)
        {
            var tempPath = Path.Combine(
                workDir ?? throw new InvalidOperationException("La sesión no tiene carpeta de GxBrain para exportar."),
                $"export_{Guid.NewGuid():N}.xpz");

            try
            {
                Log.Debug($"XpzMemoryExporter: exportando a archivo temporal '{tempPath}'.");
                var exporter = XpzServiceAccessor.CreateExporter(kb, tempPath);
                if (exporter == null)
                    throw new InvalidOperationException("No se pudo crear el exporter XPZ.");

                XpzServiceAccessor.AddObjectToExporter(exporter, obj);
                if (!XpzServiceAccessor.Export(exporter))
                    throw new InvalidOperationException($"GeneXus no pudo exportar '{obj.Name}' a XPZ.");

                if (!File.Exists(tempPath))
                    throw new InvalidOperationException("El archivo XPZ temporal no fue generado.");

                var bytes = File.ReadAllBytes(tempPath);
                return Convert.ToBase64String(bytes);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (Exception ex) { Log.Warn("[Xpz] No se pudo borrar el temporal: " + ex.Message); }
            }
        }
    }
}
