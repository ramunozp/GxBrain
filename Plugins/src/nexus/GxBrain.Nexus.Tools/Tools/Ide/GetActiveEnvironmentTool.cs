using System;
using System.Collections.Generic;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Ide
{
    public class GetActiveEnvironmentTool : KbToolBase
    {
        public override string Name => "get_active_environment";

        public override string Description =>
            "Retorna el environment activo del IDE de GeneXus: nombre, ruta de salida del generador, " +
            "y modelo GX. El environment define la plataforma destino (.NETFramework, Java, etc.) " +
            "y su directorio de output. Solo disponible dentro del IDE.";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            Log.Info($"[Sesión {session.SessionId}] Obteniendo environment activo.");
            try
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb != null)
                {
                    // Environment activo real = el modelo focalizado (CurrentModel) cae a WorkingEnvironment.
                    // kb.DesignModel.Environment apunta siempre al trunk (no es el activo).
                    var workingEnv = UIServices.KB?.WorkingEnvironment;
                    var targetModel = UIServices.KB?.CurrentModel?.Environment?.TargetModel
                                   ?? workingEnv?.TargetModel;
                    GxModel gxModel = null;
                    try { gxModel = targetModel?.GetAs<GxModel>(); }
                    catch (Exception ex) { Log.Warn("get_active_environment: GxModel no disponible: " + ex.Message); }

                    return ToolResult.Ok(new
                    {
                        environmentName = workingEnv?.TargetName,
                        versionName     = workingEnv?.VersionName,
                        environmentPath = targetModel?.TargetPath,
                        modelId         = gxModel?.Model?.Id,
                        kbName          = kb.Name,
                        kbLocation      = kb.Location
                    });
                }

                // Fallback: datos del SessionContext
                if (!string.IsNullOrWhiteSpace(session.EnvironmentPath))
                    return ToolResult.Ok(new { environmentPath = session.EnvironmentPath });

                return ToolResult.Fail(
                    "Environment activo no disponible. " +
                    "Esta tool requiere contexto del IDE de GeneXus.");
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_active_environment.", ex);
                throw;
            }
        }
    }
}
