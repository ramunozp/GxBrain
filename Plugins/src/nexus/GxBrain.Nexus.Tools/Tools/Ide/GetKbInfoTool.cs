using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Ide
{
    public class GetKbInfoTool : KbToolBase
    {
        public override string Name => "get_kb_info";

        public override string Description =>
            "Obtiene información completa de la Knowledge Base activa: nombre, ruta, versión de GeneXus, " +
            "generador, DBMS, plataforma destino, modelo, lenguaje principal y cadena de conexión (sin password).";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            Log.Info($"[Sesión {session.SessionId}] Obteniendo info de KB.");
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb != null)
                {
                    var targetModel = kb.DesignModel?.Environment?.TargetModel;
                    GxModel gxModel = null;
                    try { gxModel = targetModel?.GetAs<GxModel>(); }
                    catch (Exception ex) { Log.Warn($"[get_kb_info] GxModel no disponible: {ex.Message}."); }

                    string generator = "unknown";
                    try { generator = gxModel?.Generator?.ToString() ?? "unknown"; }
                    catch (Exception ex) { Log.Warn($"[get_kb_info] Generator no disponible: {ex.Message}."); }

                    string dbms = "unknown";
                    try { dbms = GetDbmsSafe(gxModel); }
                    catch (Exception ex) { Log.Warn($"[get_kb_info] DBMS no disponible: {ex.Message}."); }

                    string platform = "unknown";
                    try { platform = targetModel?.TargetPath ?? generator; }
                    catch (Exception ex) { Log.Warn($"[get_kb_info] Platform no disponible: {ex.Message}."); platform = generator; }

                    string mainLanguage = "unknown";
                    try { mainLanguage = GetLanguageSafe(gxModel); }
                    catch (Exception ex) { Log.Warn($"[get_kb_info] Language no disponible: {ex.Message}."); }

                    return ToolResult.Ok(new
                    {
                        name                = kb.Name,
                        location            = kb.Location,
                        userDirectory       = kb.UserDirectory,
                        sessionId           = session.SessionId,
                        connectionString    = MaskPassword(session.ConnectionString),
                        generator           = generator,
                        dbms                = dbms,
                        genexusVersion      = GetGeneXusVersion(),
                        platform            = platform,
                        modelId             = gxModel?.Model?.Id,
                        modelName           = gxModel?.Model?.Name,
                        mainLanguage        = mainLanguage
                    });
                }

                return ToolResult.Ok(new
                {
                    sessionId        = session.SessionId,
                    kbPath           = session.KbPath,
                    connectionString = MaskPassword(session.ConnectionString),
                    genexusVersion   = GetGeneXusVersion(),
                    note             = "KB no activa en el IDE — datos desde sesión."
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_kb_info.", ex);
                throw;
            }
        }

        private static string MaskPassword(string cs)
        {
            if (string.IsNullOrWhiteSpace(cs)) return cs;
            return Regex.Replace(cs, @"(Password|PWD)\s*=\s*[^;]+", "$1=***",
                RegexOptions.IgnoreCase);
        }

        private static string GetDbmsSafe(GxModel gxModel)
        {
            var model = gxModel?.Model;
            if (model == null) return "unknown";
            var dbmsProp = model.GetType().GetProperty("DBMS");
            if (dbmsProp != null)
            {
                var val = dbmsProp.GetValue(model);
                return val?.ToString() ?? "unknown";
            }
            return "unknown";
        }

        private static string GetLanguageSafe(GxModel gxModel)
        {
            var model = gxModel?.Model;
            if (model == null) return "unknown";
            var langProp = model.GetType().GetProperty("Language");
            if (langProp != null)
            {
                var val = langProp.GetValue(model);
                return val?.ToString() ?? "unknown";
            }
            return "unknown";
        }

        private static readonly GxLogger StaticLog = GxLogger.For(typeof(GetKbInfoTool));

        private static string GetGeneXusVersion()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GeneXus\GeneXus18"))
                {
                    if (key != null)
                    {
                        var version = key.GetValue("ProductVersion") as string;
                        if (!string.IsNullOrEmpty(version)) return version;
                        var installDir = key.GetValue("InstallDir") as string;
                        if (!string.IsNullOrEmpty(installDir))
                        {
                            var exe = System.IO.Path.Combine(installDir, "Genexus.exe");
                            if (System.IO.File.Exists(exe))
                            {
                                var ver = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                                return ver.FileVersion ?? "18";
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { StaticLog.Warn($"[get_kb_info] No se pudo leer la versión de GeneXus del registro: {ex.Message}."); }
            return "18";
        }
    }
}
