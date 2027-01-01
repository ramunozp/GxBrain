using System;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Xpz;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    /// <summary>Copia un objeto a la papelera antes de borrarlo.</summary>
    internal static class RecycleBinBackup
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(RecycleBinBackup));

        /// <summary>Best-effort: nunca bloquea el borrado. true si quedó la copia de ESTE borrado.</summary>
        public static bool Save(IRecycleBinRepository recycleBin, SessionContext session, KBObject obj, string name, string type)
        {
            if (recycleBin == null) return false;
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null) return false;
                var binDir = GxBrainFolders.RecycleBinDir(session);
                var xpzBase64 = XpzMemoryExporter.ExportToBase64(kb, obj, binDir);
                recycleBin.Save(session.KbPath, name, type, xpzBase64);
                // Copia visible en <KB>/web/GxBrain/papelera: el XPZ del objeto borrado, importable a mano.
                if (binDir != null)
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(binDir,
                        GxBrainFolders.RecycleBinFileName(DateTime.Now, type, name)), Convert.FromBase64String(xpzBase64));
                Log.Info($"Papelera: '{type}:{name}' guardado.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"Papelera: no se pudo guardar '{type}:{name}': {ex.Message}. El borrado continúa.");
                return false;
            }
        }
    }
}
