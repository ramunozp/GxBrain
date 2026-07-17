using System;
using System.Collections.Generic;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.UiTools;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// #3 — Genera una Home/Dashboard: un WebPanel con contenido (breadcrumb + título + cards de
    /// métrica) usando las clases del DSO. Hereda el master page del default del modelo
    /// (lo setea apply_design), así se renderiza dentro del shell (sidebar + header + contentholder).
    /// El contenido es GENERADO por params según la plantilla importada (no hardcodeado).
    /// </summary>
    public class CreateHomeTool : KbToolBase
    {
        public override string Name => "create_home";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Genera una Home/Dashboard (WebPanel) con contenido estilado por el DSO: breadcrumb, " +
            "título y cards de métrica. Hereda el master default del modelo (apply_design). " +
            "El contenido se arma con params (title, cards) según la plantilla importada.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("homeName", "string", "Nombre del WebPanel de la Home", "GxBrain_Home"),
            Optional("dsoName",    "string", "DSO a aplicar al objeto", "DSO_GxBrain"),
            Optional("masterName", "string", "Master page a aplicar al objeto", "GxBrain_WebMasterPanel"),
            Optional("title",    "string", "Título del dashboard", "Dashboard"),
            Optional("cards",    "string",
                "Cards de métrica: 'Etiqueta:Valor[:Delta][:IconoFA],...' (ej icono: 'fas fa-users')",
                "Ventas:1.2M:+12%:fas fa-dollar-sign,Usuarios:8.4k:+4%:fas fa-users,Pedidos:320:-2%:fas fa-shopping-cart,Conversión:3.4%:+0.6%:fas fa-chart-line"),
            Optional("tableRows", "string",
                "Filas de la tabla de actividad: 'col1|col2|col3|col4,...' (según la plantilla)",
                "Factura #1042|Ana Pérez|$1.250|Pagada,Factura #1041|Luis Gómez|$840|Pendiente,Factura #1040|Marta Ruiz|$2.300|Pagada")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string homeName   = GetString(parameters, "homeName", "GxBrain_Home");
            string dsoName    = GetString(parameters, "dsoName", "DSO_GxBrain");
            string masterName = GetString(parameters, "masterName", "GxBrain_WebMasterPanel");
            string title      = GetString(parameters, "title", "Dashboard");
            string cards     = GetString(parameters, "cards", "Ventas:1.2M:+12%:fas fa-dollar-sign,Usuarios:8.4k:+4%:fas fa-users,Pedidos:320:-2%:fas fa-shopping-cart,Conversión:3.4%:+0.6%:fas fa-chart-line");
            string tableRows = GetString(parameters, "tableRows", "Factura #1042|Ana Pérez|$1.250|Pagada,Factura #1041|Luis Gómez|$840|Pendiente,Factura #1040|Marta Ruiz|$2.300|Pagada");

            Log.Info($"[Sesión {session.SessionId}] create_home '{homeName}' title='{title}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                // Crear o reusar el WebPanel (idempotente).
                var wp = FindObject(model, homeName, "WebPanel") as WebPanel;
                bool created = false;
                if (wp == null)
                {
                    wp = WebPanel.Create(model);
                    wp.Name = homeName;
                    wp.Description = "Home/Dashboard generada por GxBrain";
                    created = true;
                }

                // Aplicar DSO + master AL OBJETO explícito. Props verificadas en un dump real de
                // get_object_properties: el objeto WebPanel usa 'Theme' (ThemeWebReference) y
                // 'MasterPage' (WebPanelReference). OJO: 'idMASTER_PAGE' es del MODELO, NO del objeto
                // (setearla en el objeto no hace nada → quedaba con el master Unanimo default).
                string applied = "";
                var dso = FindObject(model, dsoName, "DesignSystem");
                if (dso != null) { wp.SetPropertyValue("Theme", new ThemeWebReference(dso)); applied += $"DSO={dsoName} "; }
                else Log.Warn($"create_home: DSO '{dsoName}' no encontrado; no se aplicó Theme.");
                var master = FindObject(model, masterName, null) as WebPanel;
                if (master != null) { wp.SetPropertyValue("MasterPage", new WebPanelReference(master)); applied += $"Master={masterName}"; }
                else Log.Warn($"create_home: master '{masterName}' no encontrado; no se aplicó MasterPage.");
                wp.Save();

                // Setear el contenido (GxMultiForm con cards/tabla del DSO).
                var content = DesignSystemSource.BuildDashboardContent(title, cards, tableRows);
                var setRes = new SetWebFormContentTool().Execute(session, new Dictionary<string, object>
                    { { "objectName", homeName }, { "objectType", "WebPanel" }, { "content", content } });
                if (!setRes.Success)
                    return ToolResult.Fail($"Home creada pero falló el contenido: {setRes.Error}");

                Log.Info($"create_home OK: '{homeName}' ({(created ? "creada" : "actualizada")}). {applied}");
                return ToolResult.Ok(new
                {
                    homeName,
                    created,
                    title,
                    applied,
                    note = "Home generada con DSO + master aplicados AL OBJETO. " +
                           "IMPORTANTE: regenerá/ejecutá la KB (Run/F5) para que la app web tome los cambios — " +
                           "el navegador sirve el último build; si ves Unanimo o texto plano, es build viejo."
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en create_home '{homeName}'. Intentado: dsoName='{dsoName}' masterName='{masterName}' title='{title}' cards='{cards}' tableRows='{tableRows}'.", ex);
                throw;
            }
        }
    }
}
