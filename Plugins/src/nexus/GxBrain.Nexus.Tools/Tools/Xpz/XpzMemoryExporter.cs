using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    /// <summary>
    /// Exporta un KBObject a un XPZ en memoria (Base64) para la papelera de reciclaje.
    /// Intenta usar KBMemoryExportModelObjects del SDK vía reflexión.
    /// Fallback: exporta a archivo temporal si el export en memoria no está disponible.
    /// </summary>
    internal static class XpzMemoryExporter
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(XpzMemoryExporter));

        private const string MemoryExportModelTypeName = "KBMemoryExportModelObjects";

        internal static string ExportToBase64(KnowledgeBase kb, KBObject obj)
        {
            // Estrategia 1: KBMemoryExportModelObjects (SDK in-memory, sin archivo)
            try
            {
                var result = TryMemoryExport(kb, obj);
                if (result != null)
                {
                    Log.Debug($"XpzMemoryExporter: export en memoria OK para '{obj.Name}'.");
                    return result;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Export en memoria falló para '{obj.Name}': {ex.Message}. Usando fallback.");
            }

            // Estrategia 2: archivo temporal (fallback siempre disponible)
            return TempFileExport(kb, obj);
        }

        private static string TryMemoryExport(KnowledgeBase kb, KBObject obj)
        {
            var t = FindType(MemoryExportModelTypeName);
            if (t == null)
            {
                Log.Debug($"Tipo '{MemoryExportModelTypeName}' no encontrado en AppDomain.");
                return null;
            }

            var instance = Activator.CreateInstance(t, kb.DesignModel);

            var addMethod = t.GetMethod("AddObject", BindingFlags.Public | BindingFlags.Instance)
                         ?? t.GetMethod("Add",       BindingFlags.Public | BindingFlags.Instance);
            addMethod?.Invoke(instance, new object[] { obj });

            // Buscar método que retorne bytes o Stream
            foreach (var method in t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                                     .Where(m => m.Name.StartsWith("Export") || m.Name == "GetBytes"))
            {
                try
                {
                    var ret = method.Invoke(instance, null);
                    if (ret is byte[] bytes)
                        return Convert.ToBase64String(bytes);
                    if (ret is MemoryStream ms)
                        return Convert.ToBase64String(ms.ToArray());
                    if (ret is Stream s)
                    {
                        using (var ms2 = new MemoryStream())
                        {
                            s.CopyTo(ms2);
                            return Convert.ToBase64String(ms2.ToArray());
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug($"Método '{method.Name}' falló: {ex.Message}");
                }
            }

            // Intentar obtener bytes vía propiedad
            var dataProp = t.GetProperty("Data") ?? t.GetProperty("Items");
            if (dataProp != null)
            {
                var val = dataProp.GetValue(instance);
                if (val is byte[] b2) return Convert.ToBase64String(b2);
            }

            return null;
        }

        private static string TempFileExport(KnowledgeBase kb, KBObject obj)
        {
            var tempPath = Path.Combine(
                Path.GetTempPath(),
                $"gxbrain_recycle_{Guid.NewGuid():N}.xpz");

            try
            {
                Log.Debug($"XpzMemoryExporter: fallback a archivo temporal '{tempPath}'.");
                var exporter = XpzServiceAccessor.CreateExporter(kb, tempPath);
                if (exporter == null)
                    throw new InvalidOperationException("No se pudo crear el exporter XPZ.");

                XpzServiceAccessor.AddObjectToExporter(exporter, obj);
                XpzServiceAccessor.Export(exporter);

                if (!File.Exists(tempPath))
                    throw new InvalidOperationException("El archivo XPZ temporal no fue generado.");

                var bytes = File.ReadAllBytes(tempPath);
                return Convert.ToBase64String(bytes);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* best-effort */ }
            }
        }

        private static Type FindType(string name) =>
            AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(a => { try { return a.GetTypes(); } catch { return new Type[0]; } })
                .FirstOrDefault(t => t.Name == name);
    }
}
