using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Genera el source del lenguaje DSO de GeneXus (DesignTokens + DesignStyles) desde un TokenSet.
    /// Sintaxis aprendida de un DSO real: tokens en grupos (#colors/#radius), styles importa UnanimoWeb.
    /// </summary>
    public static class DesignSystemSource
    {
        /// <summary>Librería base de estilos web de GeneXus (la que importan los DSO web).</summary>
        public const string BaseLibrary = "GeneXusUnanimo.UnanimoWeb";

        public static string BuildTokens(string name, DesignTokenSet t)
        {
            string dark  = t.Neutrals.Count > 0 ? t.Neutrals[0] : "#1E293B";
            string light = t.Neutrals.Count > 1 ? t.Neutrals[t.Neutrals.Count - 1] : "#FFFFFF";
            // primary = ACCIÓN (botones/links): hover/active más OSCURO sobre fondo claro.
            string pHover  = Darken(t.Primary, 0.85);
            string pActive = Darken(t.Primary, 0.70);
            // secondary = MARCA (toolbar/menú, fondo OSCURO): hover/active más CLARO para que se note.
            string sHover  = Lighten(t.Secondary, 0.10);
            string sActive = Lighten(t.Secondary, 0.18);

            // Paleta con los nombres EXACTOS de token Unanimo (verificados en Unanimo_Tokens.css).
            // Clave: sidebar-bg/header-bg = var(secondary) y item-hover/active = var(secondary-hover/active),
            // por eso recolorear la TOOLBAR + el MENÚ = pisar 'secondary' + 'on-secondary'.
            var col = new List<KeyValuePair<string, string>>
            {
                // — Acción (botones, links, separadores) —
                new KeyValuePair<string,string>("primary",            t.Primary),
                new KeyValuePair<string,string>("primary-enabled",    t.Primary),
                new KeyValuePair<string,string>("primary-hover",      pHover),
                new KeyValuePair<string,string>("primary-active",     pActive),
                new KeyValuePair<string,string>("primary-disabled",   "#CBD5E1"),
                new KeyValuePair<string,string>("primary-hover-20",   Rgba(t.Primary, "0.2")),
                new KeyValuePair<string,string>("border-primary-hover", pHover),
                new KeyValuePair<string,string>("on-primary",         light),
                // — Marca: toolbar + menú (sidebar-bg/header-bg derivan de secondary) —
                new KeyValuePair<string,string>("secondary",          t.Secondary),
                new KeyValuePair<string,string>("secondary-enabled",  t.Secondary),
                new KeyValuePair<string,string>("secondary-hover",    sHover),
                new KeyValuePair<string,string>("secondary-active",   sActive),
                new KeyValuePair<string,string>("on-secondary",       t.OnSecondary),
                new KeyValuePair<string,string>("sidebar-bg",         t.Secondary),
                new KeyValuePair<string,string>("header-bg",          t.Secondary),
                new KeyValuePair<string,string>("item-hover",         sHover),
                new KeyValuePair<string,string>("item-active",        sActive),
                // — Superficies / fondo / texto del cuerpo —
                new KeyValuePair<string,string>("surface",            light),
                new KeyValuePair<string,string>("background",         "#F1F5F9"),
                new KeyValuePair<string,string>("alt-surface",        "#F1F5F9"),
                new KeyValuePair<string,string>("form-container-bg",  light),
                new KeyValuePair<string,string>("overlay-bg",         light),
                new KeyValuePair<string,string>("attribute-bg",       light),
                new KeyValuePair<string,string>("attribute-select-bg",light),
                new KeyValuePair<string,string>("on-background",      dark),
                new KeyValuePair<string,string>("row-hover",          Rgba(t.Primary, "0.08")),
                new KeyValuePair<string,string>("gray01",             "#E2E8F0"),
                new KeyValuePair<string,string>("gray02",             "#CBD5E1"),
                new KeyValuePair<string,string>("gray03",             "#64748B"),
                new KeyValuePair<string,string>("gray04",             "#94A3B8"),
                // — Semánticos —
                new KeyValuePair<string,string>("error-dark",         t.Danger),
                new KeyValuePair<string,string>("error-light",        Lighten(t.Danger, 0.85)),
                new KeyValuePair<string,string>("warning-dark",       t.Warning),
                new KeyValuePair<string,string>("warning-light",      Lighten(t.Warning, 0.85)),
                new KeyValuePair<string,string>("success-dark",       t.Success),
                new KeyValuePair<string,string>("success-light",      Lighten(t.Success, 0.85)),
                new KeyValuePair<string,string>("on-disabled",        "#E2E8F0"),
            };

            var sb = new StringBuilder();
            sb.AppendLine($"tokens {name}");
            sb.AppendLine("{");
            sb.AppendLine("    #colors");
            sb.AppendLine("    {");
            foreach (var kv in col) sb.AppendLine($"        {kv.Key}: {kv.Value};");
            sb.AppendLine("    }");
            // #fonts: pisa la familia tipográfica de Unanimo con la del template (carga vía @import
            // en BuildStyles). Sin esto el tipo de letra queda en el default de Unanimo.
            string fam = (t.FontFamily ?? "").Split(',')[0].Trim().Trim('"', '\'');
            if (fam.Length > 0)
            {
                sb.AppendLine("    #fonts");
                sb.AppendLine("    {");
                sb.AppendLine($"        primary-light: {fam};");
                sb.AppendLine($"        primary-regular: {fam};");
                sb.AppendLine($"        primary-semibold: {fam};");
                sb.AppendLine($"        primary-bold: {fam};");
                sb.AppendLine("    }");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        // ── Color math (para derivar una paleta coherente desde los tokens base) ──
        private static Color Parse(string hex)
        {
            try { return ColorTranslator.FromHtml(hex); } catch { return Color.FromArgb(60, 80, 224); }
        }
        private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        private static int Clamp(double v) => (int)System.Math.Max(0, System.Math.Min(255, v));
        private static string Darken(string hex, double f)
        {
            var c = Parse(hex);
            return ToHex(Color.FromArgb(Clamp(c.R * f), Clamp(c.G * f), Clamp(c.B * f)));
        }
        private static string Lighten(string hex, double f)
        {
            var c = Parse(hex);
            return ToHex(Color.FromArgb(Clamp(c.R + (255 - c.R) * f), Clamp(c.G + (255 - c.G) * f), Clamp(c.B + (255 - c.B) * f)));
        }
        private static string Rgba(string hex, string alpha)
        {
            var c = Parse(hex);
            return $"rgba({c.R}, {c.G}, {c.B}, {alpha})";
        }

        /// <summary>
        /// Control UC del sidebar Unanimo, EXACTO como lo trae el XPZ del master (gxControlType +
        /// PATTERN_ELEMENT_CUSTOM_PROPERTIES: ControlName=SidebarMenu, SidebarItems=&amp;sidebarItems).
        /// Se reusa tal cual para no romper el binding a la variable ni los eventos del sidebar.
        /// </summary>
        private const string SidebarUcw =
            "<ucw gxControlType=\"-1054227045\" PATTERN_ELEMENT_CUSTOM_PROPERTIES=\"" +
            "&lt;Properties&gt;&lt;Property&gt;&lt;Name&gt;ControlName&lt;/Name&gt;&lt;Value&gt;SidebarMenu&lt;/Value&gt;&lt;/Property&gt;" +
            "&lt;Property&gt;&lt;Name&gt;SidebarItems&lt;/Name&gt;&lt;Value&gt;&amp;amp;sidebarItems&lt;/Value&gt;&lt;/Property&gt;&lt;/Properties&gt;\" />";

        /// <summary>
        /// Shell COMPLETO del master: sidebar real (rail izquierdo) + columna principal con
        /// header (GxbCard) + &lt;contentholder&gt; + footer. Generado por GxBrain (no por el XPZ):
        /// el XPZ solo aporta el wiring del sidebar (variable/eventos/DP); GxBrain define el layout.
        /// brand = texto del header, según la plantilla importada.
        /// </summary>
        public static string BuildMasterShell(string brand = "GxBrain")
        {
            // PATRÓN UNANIMO (del XPZ real, que funciona): el ucw del sidebar se AUTO-POSICIONA como
            // rail fijo full-height; el contenido va en una tabla con class="expandible-container"
            // (que ya deja el margen izquierdo para el sidebar). NO meter el sidebar en una celda flex.
            // La TOPBAR va DENTRO del expandible-container, arriba del contentholder → arranca donde
            // termina el sidebar (no full-width sobre el sidebar). Estructura: sidebar / [topbar + content].
            return
            "<GxMultiForm rootId=\"1\" version=\"html:15.0.0;layout:17.11.0\">" +
            "<Form id=\"1\" type=\"layout\"><detail><layout>" +
            "<table controlName=\"MainTable\" tableType=\"Responsive\" responsiveSizes=\"[]\">" +
              // Fila 1: sidebar (se auto-posiciona como rail fijo)
              "<row><cell>" + SidebarUcw + "</cell></row>" +
              // Fila 2: contenedor de contenido (con margen para el sidebar) → topbar + contentholder
              "<row><cell>" +
                "<table controlName=\"Content\" class=\"expandible-container\" tableType=\"Responsive\" responsiveSizes=\"[{&quot;scale&quot;:&quot;sm&quot;,&quot;rows&quot;:[[{&quot;width&quot;:100}]]}]\">" +
                  "<row><cell>" +
                    "<table controlName=\"Topbar\" class=\"GxbToolbar\" tableType=\"Flex\" alignItems=\"Center\">" +
                      $"<row><cell flexGrow=\"1\"><textblock controlName=\"BrandTitle\" class=\"GxbBrand\" caption=\"{brand}\" /></cell></row>" +
                    "</table>" +
                  "</cell></row>" +
                  "<row><cell><contentholder controlName=\"ContentHolder\" /></cell></row>" +
                "</table>" +
              "</cell></row>" +
            "</table>" +
            "</layout></detail></Form></GxMultiForm>";
        }

        /// <summary>
        /// Contenido de una Home/Dashboard (va dentro del &lt;contentholder&gt; del master):
        /// breadcrumb + título + cards de métrica (label/valor/delta) + fila de paneles + tabla de
        /// actividad — todo con clases del DSO. GENERADO por params según la plantilla (no fijo).
        /// cardsCsv = "Etiqueta:Valor[:Delta],..." (delta opcional). tableCsv = filas "a|b|c".
        /// </summary>
        public static string BuildDashboardContent(string title = "Dashboard",
            string cardsCsv = "Ventas:1.2M:+12%:fas fa-dollar-sign,Usuarios:8.4k:+4%:fas fa-users,Pedidos:320:-2%:fas fa-shopping-cart,Conversión:3.4%:+0.6%:fas fa-chart-line",
            string tableCsv = "Factura #1042|Ana Pérez|$1.250|Pagada,Factura #1041|Luis Gómez|$840|Pendiente,Factura #1040|Marta Ruiz|$2.300|Pagada")
        {
            // — Cards de métrica: icono + label + valor + delta —
            var cards = (cardsCsv ?? string.Empty)
                .Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var cardCells = new StringBuilder();
            int i = 0;
            foreach (var c in cards)
            {
                var parts = c.Split(':');
                string lbl   = Xml(parts[0].Trim());
                string val   = Xml(parts.Length > 1 ? parts[1].Trim() : "");
                string delta = parts.Length > 2 ? Xml(parts[2].Trim()) : "";
                string icon  = parts.Length > 3 ? parts[3].Trim() : "";
                var inner = new StringBuilder();
                if (icon.Length > 0)
                    inner.Append($"<row><cell flexGrow=\"0\">{HtmlIcon($"CardIcon{i}", icon, "GxbMetricIcon")}</cell></row>");
                inner.Append($"<row><cell><textblock controlName=\"CardLbl{i}\" class=\"GxbMetricLabel\" caption=\"{lbl}\" /></cell></row>");
                inner.Append($"<row><cell><textblock controlName=\"CardVal{i}\" class=\"GxbMetricValue\" caption=\"{val}\" /></cell></row>");
                if (delta.Length > 0)
                    inner.Append($"<row><cell><textblock controlName=\"CardDelta{i}\" class=\"GxbMetricDelta\" caption=\"{delta}\" /></cell></row>");
                cardCells.Append(
                    $"<cell flexGrow=\"1\"><table controlName=\"Card{i}\" class=\"GxbCard\" tableType=\"Flex\" flexDirection=\"Column\">" +
                      inner + "</table></cell>");
                i++;
            }

            // — Tabla de actividad reciente —
            // OJO: en una flex-table 'column' cada <cell> se apila; para una GRILLA real cada fila
            // debe ser su PROPIA flex-table 'row' anidada (sino GeneXus aplana todas las celdas).
            var rows = (tableCsv ?? string.Empty)
                .Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            string[] heads = { "Documento", "Cliente", "Monto", "Estado" };
            var tbl = new StringBuilder();
            tbl.Append("<table controlName=\"ActTable\" tableType=\"Flex\" flexDirection=\"Column\"><row><cell>");
            // Fila de encabezado (flex row anidada)
            tbl.Append("<table controlName=\"ActHead\" class=\"GxbTableRow\" tableType=\"Flex\" flexDirection=\"Row\"><row>");
            for (int h = 0; h < heads.Length; h++)
                tbl.Append($"<cell flexGrow=\"1\"><textblock controlName=\"H{h}\" class=\"GxbTableHead\" caption=\"{Xml(heads[h])}\" /></cell>");
            tbl.Append("</row></table>");
            tbl.Append("</cell></row>");
            int r = 0;
            foreach (var row in rows)
            {
                var cols = row.Split('|');
                tbl.Append("<row><cell>");
                tbl.Append($"<table controlName=\"ActRow{r}\" class=\"GxbTableRow\" tableType=\"Flex\" flexDirection=\"Row\"><row>");
                for (int cIdx = 0; cIdx < heads.Length; cIdx++)
                {
                    string cell = Xml(cIdx < cols.Length ? cols[cIdx].Trim() : "");
                    tbl.Append($"<cell flexGrow=\"1\"><textblock controlName=\"R{r}C{cIdx}\" class=\"GxbCell\" caption=\"{cell}\" /></cell>");
                }
                tbl.Append("</row></table>");
                tbl.Append("</cell></row>");
                r++;
            }
            tbl.Append("</table>");

            return
            "<GxMultiForm rootId=\"1\" version=\"html:15.0.0;layout:17.11.0\">" +
            "<Form id=\"1\" type=\"layout\"><detail><layout>" +
            "<table controlName=\"DashTable\" tableType=\"Flex\" flexDirection=\"Column\">" +
              "<row><cell><textblock controlName=\"Crumb\" class=\"GxbCrumb\" caption=\"Home / " + Xml(title) + "\" /></cell></row>" +
              $"<row><cell><textblock controlName=\"DashTitle\" class=\"GxbTitle\" caption=\"{Xml(title)}\" /></cell></row>" +
              // Cards
              "<row><cell>" +
                "<table controlName=\"Cards\" tableType=\"Flex\" flexDirection=\"Row\">" +
                  "<row>" + cardCells + "</row>" +
                "</table>" +
              "</cell></row>" +
              // Tabla de actividad dentro de una card
              "<row><cell>" +
                "<table controlName=\"ActCard\" class=\"GxbCard\" tableType=\"Flex\" flexDirection=\"Column\">" +
                  "<row><cell><textblock controlName=\"ActTitle\" class=\"GxbSubtitle\" caption=\"Actividad reciente\" /></cell></row>" +
                  "<row><cell>" + tbl + "</cell></row>" +
                "</table>" +
              "</cell></row>" +
            "</table>" +
            "</layout></detail></Form></GxMultiForm>";
        }

        private static string Xml(string s) => (s ?? string.Empty)
            .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        /// <summary>
        /// Textblock que renderiza un icono FontAwesome. Modo GeneXus-NATIVO (verificado en
        /// WorkWithPlus/DynamicForms.xml): caption con el &lt;i class="fas fa-X"&gt; + propiedad
        /// GxFormat=HTML vía PATTERN_ELEMENT_CUSTOM_PROPERTIES (sin esto GeneXus escapa el HTML).
        /// faClass ej: "fas fa-shopping-cart". Requiere FontAwesome cargado (el DSO lo importa).
        /// </summary>
        private static string HtmlIcon(string controlName, string faClass, string cssClass)
        {
            string icon = Xml($"<i class=\"{faClass}\"></i>");
            const string htmlFmt =
                "&lt;Properties&gt;&lt;Property&gt;&lt;Name&gt;GxFormat&lt;/Name&gt;&lt;Value&gt;HTML&lt;/Value&gt;&lt;/Property&gt;&lt;/Properties&gt;";
            return $"<textblock controlName=\"{controlName}\" class=\"{cssClass}\" caption=\"{icon}\" " +
                   $"PATTERN_ELEMENT_CUSTOM_PROPERTIES=\"{htmlFmt}\" />";
        }

        public static string BuildStyles(string name, string baseLibrary = null, string iconCssUrl = null, string fontCssUrl = null)
        {
            if (string.IsNullOrWhiteSpace(baseLibrary)) baseLibrary = BaseLibrary;
            var sb = new StringBuilder();
            sb.AppendLine($"styles {name}");
            sb.AppendLine("{");
            // CSS externo (comillas = import por URL). FontAwesome: GeneXus base no lo bundlea →
            // sin esto los iconos fas/far/fab no renderizan. Fuente: Google Fonts del template.
            if (!string.IsNullOrWhiteSpace(iconCssUrl))
                sb.AppendLine($"    @import \"{iconCssUrl}\";");
            if (!string.IsNullOrWhiteSpace(fontCssUrl))
                sb.AppendLine($"    @import \"{fontCssUrl}\";");
            sb.AppendLine($"    @import {baseLibrary};");
            // Clases propias GxBrain desde el catálogo (fuente de verdad única).
            foreach (var region in DesignCatalog.Specs.GroupBy(s => s.Region))
            {
                sb.AppendLine();
                sb.AppendLine($"    #region {region.Key}");
                foreach (var spec in region)
                {
                    sb.AppendLine($"        .{spec.Name} {{");
                    foreach (var prop in spec.DsoBody.Split(';'))
                    {
                        var p = prop.Trim();
                        if (p.Length > 0) sb.AppendLine($"            {p};");
                    }
                    sb.AppendLine("        }");
                }
                sb.AppendLine("    #endregion");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }
    }
}
