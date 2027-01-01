using System;
using System.Threading.Tasks;
using GxBrain.Nexus.Plugin.Notices;

namespace GxBrain.Nexus.Plugin
{
    // Aviso de versión nueva (la descarga e instalación las hace GxBrain.Connect).
    public partial class GxBrainCoordinator
    {
#if GX16
        private const string UpdateGxTarget = "16";
#else
        private const string UpdateGxTarget = "18";
#endif
        private UpdateService _updates;

        private UpdateService CreateUpdateService()
            => new UpdateService(GitHubReleaseFetcher.FetchLatestAsync, GetDisplayVersion(), UpdateGxTarget,
                new SkippedVersionStore(SkippedVersionStore.DefaultPath));

        /// <summary>Consulta al arrancar (en segundo plano) y avisa en Output si hay versión nueva no omitida.</summary>
        private async Task CheckUpdateAsync()
        {
            try
            {
                var info = await _updates.GetAsync();
                if (info.Available && !info.Skipped) WriteOutputLine(UpdateTexts.OutputLine(info));
            }
            catch (Exception ex) { Log.Warn("[Update] CheckUpdateAsync falló: " + ex.Message); }
        }
    }
}
