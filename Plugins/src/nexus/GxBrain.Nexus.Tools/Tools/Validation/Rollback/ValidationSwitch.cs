using System;
using System.IO;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Interruptor validacionConDeshacer (web/GxBrain/validacion-deshacer.txt). Apagado por defecto.</summary>
    public static class ValidationSwitch
    {
        public const string FileName = "validacion-deshacer.txt";
        public const string OnLine = "validacionConDeshacer=true";
        private static readonly GxLogger Log = GxLogger.For(typeof(ValidationSwitch));

        public static bool IsOn(SessionContext session)
        {
            var permission = ProbeRollbackTool.PermissionPath(session);
            if (permission == null) return false;
            var path = Path.Combine(Path.GetDirectoryName(permission), FileName);
            try
            {
                if (!File.Exists(path)) return false;
                foreach (var line in File.ReadAllLines(path))
                    if (string.Equals(line.Replace(" ", "").Trim(), OnLine, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            catch (Exception ex)
            {
                Log.Warn($"[validacion-deshacer] No se pudo leer '{path}': {ex.Message}. Queda apagado.");
                return false;
            }
        }
    }
}
