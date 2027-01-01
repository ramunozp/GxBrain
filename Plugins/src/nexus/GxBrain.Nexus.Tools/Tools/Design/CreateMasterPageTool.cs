using System;
using System.Collections.Generic;
using System.IO;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.UiTools;
using GxBrain.Nexus.Tools.Tools.Xpz;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// #2 — Importa la master page base de GxBrain (GxBrain_MP.xpz, que vive junto al plugin en
    /// &lt;GeneXus&gt;/Packages/GxBrain) a la KB. Es un "Web Master Panel" (WEB_COMP=Master) con
    /// un &lt;contentholder&gt; y que importa UnanimoWeb. No se puede crear por API directa; se importa.
    /// </summary>
    public class CreateMasterPageTool : KbToolBase
    {
        public override string Name => "create_masterpage";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Importa la master page base de GxBrain (GxBrain_MP.xpz) a la KB: un Web Master Panel " +
            "(WEB_COMP=Master) con ContentHolder. El XPZ vive junto al plugin (Packages/GxBrain).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("xpzPath", "string",
                "Ruta del XPZ. Si se omite, se busca GxBrain_MP.xpz junto al plugin.", null),
            Optional("brand", "string", "Texto/marca del header del master (según la plantilla)", "GxBrain")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.MasterPageUnavailable);
#else
            string xpzPath = GetString(parameters, "xpzPath", null);
            string brand   = GetString(parameters, "brand", "GxBrain");
            try
            {
                if (string.IsNullOrWhiteSpace(xpzPath))
                {
                    var pluginDir = Path.GetDirectoryName(typeof(CreateMasterPageTool).Assembly.Location);
                    xpzPath = Path.Combine(pluginDir ?? string.Empty, "GxBrain_MP.xpz");
                }
                if (!File.Exists(xpzPath))
                    return ToolResult.Fail($"No se encontró el XPZ de la master page: '{xpzPath}'. " +
                                           "Debe estar junto al plugin (Packages/GxBrain) o pasar 'xpzPath'.");

                Log.Info($"[Sesión {session.SessionId}] create_masterpage importando '{xpzPath}'.");

                // Reusa import_xpz (overwrite para idempotencia en re-imports)
                var result = new ImportXpzTool().Execute(session, new Dictionary<string, object>
                    { { "filePath", xpzPath }, { "overwrite", true } });
                if (!result.Success)
                    return ToolResult.Fail($"Falló la importación del XPZ: {result.Error}");

                // El XPZ aporta el WIRING del sidebar (variable &sidebarItems + eventos + DP + SDT).
                // GxBrain define el LAYOUT: se sobrescribe el WebForm con el shell completo
                // (sidebar real como rail izquierdo + header + contentholder + footer). El ucw se
                // reusa EXACTO, así no se rompe el binding ni los eventos del sidebar.
                bool shellApplied = false;
                string shellNote;
                var shell = DesignSystemSource.BuildMasterShell(brand);
                var setRes = new SetWebFormContentTool().Execute(session, new Dictionary<string, object>
                    { { "objectName", "GxBrain_WebMasterPanel" }, { "objectType", "MasterPage" }, { "content", shell } });
                if (setRes.Success)
                {
                    shellApplied = true;
                    shellNote = "Shell completo aplicado: sidebar (rail izq) + header + contenido + footer.";
                }
                else
                {
                    // Falla no fatal: el master quedó importado igual (con el layout del XPZ).
                    shellNote = $"Master importado, pero no se pudo aplicar el shell completo: {setRes.Error}";
                    Log.Warn($"create_masterpage: shell no aplicado. {setRes.Error}");
                }

                return ToolResult.Ok(new
                {
                    masterPage = "GxBrain_WebMasterPanel",
                    xpz = xpzPath,
                    brand,
                    shellApplied,
                    includes = new[] { "GxBrain_WebMasterPanel (Web Master Panel + sidebar)",
                                       "GxBrain_SidebarItems (SDT)", "General.UI.GxBrain_SidebarItemsDP (DataProvider)" },
                    note = shellNote + " Personaliza el menú editando el DP GxBrain_SidebarItemsDP. " +
                           "El contenido va en una Home (create_home), que se renderiza en el contentholder."
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en create_masterpage.", ex);
                return ToolResult.Fail(BuildSaveError("crear la master page", ex));
            }
#endif
        }
    }
}
