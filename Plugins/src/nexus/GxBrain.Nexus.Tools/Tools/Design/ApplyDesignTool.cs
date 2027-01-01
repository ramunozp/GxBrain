using System;
using System.Collections.Generic;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Conecta el importador: deja el diseño USABLE a nivel modelo —
    /// setea el DSO como design system default (MODEL.Theme) y la master page default
    /// (MODEL.idMASTER_PAGE). Así todas las pantallas adoptan el look + el shell.
    /// </summary>
    public class ApplyDesignTool : KbToolBase
    {
        public override string Name => "apply_design";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Aplica un diseño a nivel modelo: setea el DSO como design system default y la master page " +
            "default. Las pantallas adoptan el look (DSO) y el shell (master). Conecta el importador.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("dsoName",    "string", "DSO a activar como default", "DSO_GxBrain"),
            Optional("masterName", "string", "Master page a setear como default", "GxBrain_WebMasterPanel")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
            string dsoName    = GetString(parameters, "dsoName", "DSO_GxBrain");
            string masterName = GetString(parameters, "masterName", "GxBrain_WebMasterPanel");

            Log.Info($"[Sesión {session.SessionId}] apply_design dso='{dsoName}' master='{masterName}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var dso = FindObject(model, dsoName, "DesignSystem");
                if (dso == null) return ToolResult.Fail($"DSO '{dsoName}' no encontrado. Usa list_dsos.");

                var master = FindObject(model, masterName, null) as WebPanel;
                if (master == null) return ToolResult.Fail($"Master page '{masterName}' (WebPanel) no encontrada. Impórtala con create_masterpage.");

                // Propiedades a nivel MODELO. OJO: cada prop espera su CustomType propio
                // (verificado en ModelDefinition.xml + reflexión), NO un KBObjectReference genérico:
                //   Theme         → ThemeWebReference(KBObject)   [prop hidden, default DSO/Theme]
                //   idMASTER_PAGE → WebPanelReference(WebPanel)   [Default Master Page]
                var previousTheme = model.GetPropertyValue("Theme");
                var previousMaster = model.GetPropertyValue("idMASTER_PAGE");
                var theme = new ThemeWebReference(dso);
                var masterReference = new WebPanelReference(master);
                model.SetPropertyValue("Theme", theme);
                model.SetPropertyValue("idMASTER_PAGE", masterReference);
                model.Save(); // SetPropertyValue solo cambia la memoria

                var diff = new ReadBackDiff()
                    .Add("design system default", theme, model.GetPropertyValue("Theme"))
                    .Add("master page default", masterReference, model.GetPropertyValue("idMASTER_PAGE"))
                    .Result;
                if (diff != null)
                    return ReadBackFailed("el diseño por defecto del modelo", diff, () =>
                    {
                        if (previousTheme != null) model.SetPropertyValue("Theme", previousTheme);
                        if (previousMaster != null) model.SetPropertyValue("idMASTER_PAGE", previousMaster);
                        model.Save();
                    });

                Log.Info($"apply_design OK: DSO '{dsoName}' + master '{masterName}' seteados como default del modelo.");
                return ToolResult.Ok(new
                {
                    designSystemDefault = dsoName,
                    masterPageDefault = masterName,
                    note = "DSO y master page seteados como default del modelo. Las pantallas nuevas/heredadas los adoptan. " +
                           "Pendiente: poblar el menú del sidebar (DataProvider GxBrain_SidebarItemsDP)."
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en apply_design.", ex);
                return ToolResult.Fail(BuildSaveError($"aplicar el diseño '{dsoName}' + master '{masterName}'", ex));
            }
#endif
        }
    }
}
