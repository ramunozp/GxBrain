using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Importador de plantilla end-to-end: dada una URL, baja la plantilla, extrae su diseño REAL
    /// (paleta/fuente/layout/marca + componentes) y lo reproduce en GeneXus: DSO con el nombre de la
    /// plantilla + master page + apply al modelo + Home con cards/tabla. El resultado corre con la
    /// identidad visual de la plantilla, adaptada a controles GeneXus.
    /// </summary>
    public class ImportTemplateTool : KbToolBase
    {
        public override string Name => "import_template";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Importa una plantilla web (URL): baja HTML/CSS, extrae paleta/fuente/layout/marca + " +
            "componentes reales, y reproduce el diseño en GeneXus (DSO + master + Home), seteando " +
            "propiedades a nivel modelo. Pipeline completo: fetch→analyze→create_design→master→apply→home.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("url", "string", "URL de la plantilla a importar (ej: https://demo.tailadmin.com/)"),
            Optional("dsoName", "string", "Nombre del DSO. Si se omite, se deriva de la marca (DSO_<Marca>).", null),
            Optional("analyzeOnly", "boolean", "Si true, solo analiza y devuelve el plan (no crea objetos).", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
            string url = GetString(parameters, "url");
            string dsoNameParam = GetString(parameters, "dsoName", null);
            bool analyzeOnly = GetBool(parameters, "analyzeOnly", false);

            Log.Info($"[Sesión {session.SessionId}] import_template url='{url}' analyzeOnly={analyzeOnly}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");
                if (string.IsNullOrWhiteSpace(url)) return ToolResult.Fail("Falta la URL de la plantilla.");

                // 1) Fetch + analyze (diseño REAL, no inventado)
                FetchedTemplate fetched;
                try { fetched = TemplateFetcher.Fetch(url); }
                catch (Exception ex) { return ToolResult.Fail($"No se pudo bajar la plantilla '{url}': {ex.Message}"); }

                var plan = TemplateAnalyzer.Analyze(fetched.Html, fetched.Css, url);

                string safe = Sanitize(plan.Brand);
                string dsoName  = !string.IsNullOrWhiteSpace(dsoNameParam) ? dsoNameParam : $"DSO_{safe}";
                string homeName = $"{safe}_Home";
                const string masterName = "GxBrain_WebMasterPanel";

                if (analyzeOnly)
                {
                    return ToolResult.Ok(new
                    {
                        url, brand = plan.Brand, dsoName, layout = plan.Layout,
                        tokens = plan.Tokens, cards = plan.Cards, tableRows = plan.TableRows,
                        cssUrls = fetched.CssUrls, notes = plan.Notes
                    });
                }

                var steps = new List<object>();

                // 2) DSO con el nombre de la plantilla
                var design = new CreateDesignTool().Execute(session, new Dictionary<string, object>
                {
                    { "name", dsoName }, { "source", url }, { "tokensJson", TokensJson(plan.Tokens) }
                });
                steps.Add(new { step = "create_design", ok = design.Success, info = design.Success ? (object)design.Data : design.Error });
                if (!design.Success) return ToolResult.Fail($"create_design falló: {design.Error}");

                // 3) Master page (marca de la plantilla)
                var master = new CreateMasterPageTool().Execute(session, new Dictionary<string, object>
                {
                    { "brand", plan.Brand }
                });
                steps.Add(new { step = "create_masterpage", ok = master.Success, info = master.Success ? (object)master.Data : master.Error });

                // 3b) Poblar el MENÚ real del template (jerárquico) en el sidebar (escribir el DataProvider).
                if (plan.Menu.Count > 0)
                {
                    var dpSource = SidebarSource.Build(plan.Menu);
                    var menuRes = new Tools.Parts.SetPartContentTool().Execute(session, new Dictionary<string, object>
                    {
                        { "objectName", "GxBrain_SidebarItemsDP" }, { "objectType", "DataProvider" },
                        { "partName", "SourcePart" }, { "content", dpSource }
                    });
                    int subs = 0; foreach (var n in plan.Menu) subs += n.Children.Count;
                    steps.Add(new { step = "populate_sidebar", ok = menuRes.Success,
                        info = menuRes.Success ? (object)$"{plan.Menu.Count} ítems, {subs} subítems" : menuRes.Error });
                }

                // 4) Apply al modelo (DSO + master como default)
                var apply = new ApplyDesignTool().Execute(session, new Dictionary<string, object>
                {
                    { "dsoName", dsoName }, { "masterName", masterName }
                });
                steps.Add(new { step = "apply_design", ok = apply.Success, info = apply.Success ? (object)apply.Data : apply.Error });

                // 5) Home con los componentes detectados (o defaults coloreados por el DSO)
                var homeArgs = new Dictionary<string, object>
                {
                    { "homeName", homeName }, { "dsoName", dsoName }, { "masterName", masterName },
                    { "title", $"{plan.Brand} Dashboard" }
                };
                if (plan.Cards.Count > 0)     homeArgs["cards"] = string.Join(",", plan.Cards);
                if (plan.TableRows.Count > 0) homeArgs["tableRows"] = string.Join(",", plan.TableRows);
                var home = new CreateHomeTool().Execute(session, homeArgs);
                steps.Add(new { step = "create_home", ok = home.Success, info = home.Success ? (object)home.Data : home.Error });

                Log.Info($"import_template OK: brand='{plan.Brand}', dso='{dsoName}', home='{homeName}'.");
                return ToolResult.Ok(new
                {
                    url, brand = plan.Brand, dsoName, homeName, layout = plan.Layout,
                    tokens = plan.Tokens, menu = plan.Menu,
                    cardsDetected = plan.Cards.Count, tableRowsDetected = plan.TableRows.Count,
                    steps, notes = plan.Notes,
                    next = "Regenera/Run en GeneXus para ver el render con la identidad de la plantilla."
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en import_template.", ex);
                return ToolResult.Fail(BuildSaveError($"importar la plantilla '{url}'", ex));
            }
#endif
        }

        private static string TokensJson(DesignTokenSet t)
        {
            var o = new JObject
            {
                ["primary"] = t.Primary, ["secondary"] = t.Secondary, ["onSecondary"] = t.OnSecondary,
                ["accent"] = t.Accent, ["success"] = t.Success, ["warning"] = t.Warning, ["danger"] = t.Danger,
                ["fontFamily"] = t.FontFamily, ["radius"] = t.Radius,
                ["neutrals"] = new JArray(t.Neutrals)
            };
            return o.ToString();
        }

        /// <summary>Nombre de objeto GeneXus válido desde la marca (alfanumérico, empieza con letra).</summary>
        private static string Sanitize(string brand)
        {
            var s = Regex.Replace(brand ?? "", "[^A-Za-z0-9]+", "_").Trim('_');
            if (s.Length == 0) s = "Template";
            if (!char.IsLetter(s[0])) s = "T_" + s;
            return s.Length > 30 ? s.Substring(0, 30) : s;
        }
    }
}
