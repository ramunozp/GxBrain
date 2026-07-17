using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Extrae un TemplatePlan del HTML/CSS REAL de una plantilla (no inventa colores).
    /// Heurísticas marcadas: rankea colores por frecuencia + clasifica por HSL para mapear a la
    /// paleta GeneXus (primary=acción, secondary=marca/sidebar, background, on-background). El plan
    /// se devuelve para que el caller/LLM pueda revisar/ajustar el mapeo semántico.
    /// </summary>
    public static class TemplateAnalyzer
    {
        public static TemplatePlan Analyze(string html, string css, string url)
        {
            var plan = new TemplatePlan { SourceUrl = url };
            html = html ?? "";
            css = css ?? "";

            ExtractColors(css, plan);
            ExtractTypography(css, plan);
            ExtractRadiusShadow(css, plan);
            plan.Layout = DetectLayout(html);
            plan.Brand = DetectBrand(html);
            ExtractMenu(html, plan);
            ExtractCards(html, plan);
            ExtractTable(html, plan);

            plan.Notes.Add($"layout={plan.Layout}, brand='{plan.Brand}', cards={plan.Cards.Count}, tableRows={plan.TableRows.Count}");
            return plan;
        }

        // ── Colores ──────────────────────────────────────────────────────────
        private static void ExtractColors(string css, TemplatePlan plan)
        {
            // Frecuencia de cada color (hex normalizado) en el CSS.
            var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Bump(string hex) { if (hex == null) return; freq[hex] = freq.TryGetValue(hex, out var n) ? n + 1 : 1; }

            foreach (Match m in Regex.Matches(css, "#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})\\b"))
                Bump(NormHex("#" + m.Groups[1].Value));
            foreach (Match m in Regex.Matches(css, "rgba?\\(([^)]+)\\)", RegexOptions.IgnoreCase))
                Bump(RgbToHex(m.Groups[1].Value));

            // Custom properties con nombre semántico (--primary, --brand, --color-success, etc.)
            string NamedProp(params string[] keys)
            {
                foreach (var key in keys)
                {
                    var m = Regex.Match(css, "--[\\w-]*" + key + "[\\w-]*\\s*:\\s*(#[0-9a-fA-F]{3,6}|rgba?\\([^)]+\\))",
                        RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        var v = m.Groups[1].Value;
                        return v.StartsWith("#") ? NormHex(v) : RgbToHex(v.Substring(v.IndexOf('(') + 1).TrimEnd(')'));
                    }
                }
                return null;
            }

            var ranked = freq.Where(k => !IsNearWhiteOrBlack(k.Key))
                             .OrderByDescending(k => k.Value).Select(k => k.Key).ToList();

            // primary = acción: prop nombrada > color vívido más frecuente
            string primary = NamedProp("primary", "brand", "accent")
                             ?? ranked.FirstOrDefault(c => Sat(c) > 0.30 && L(c) > 0.25 && L(c) < 0.70)
                             ?? ranked.FirstOrDefault() ?? "#4F46E5";
            // secondary = marca/sidebar (fondo oscuro): prop > oscuro más frecuente > derivado
            string secondary = NamedProp("secondary", "sidebar", "dark", "navbar")
                               ?? freq.Keys.Where(c => L(c) < 0.28).OrderByDescending(c => freq[c]).FirstOrDefault()
                               ?? Darken(primary, 0.55);
            // background del contenido (claro)
            string background = freq.Keys.Where(c => L(c) > 0.92).OrderByDescending(c => freq[c]).FirstOrDefault()
                               ?? "#F1F5F9";
            // texto del cuerpo (oscuro casi neutro)
            string textDark = freq.Keys.Where(c => L(c) < 0.30 && Sat(c) < 0.35).OrderByDescending(c => freq[c]).FirstOrDefault()
                             ?? "#1E293B";

            var t = plan.Tokens;
            t.Primary = primary;
            t.Secondary = secondary;
            t.OnSecondary = L(secondary) < 0.5 ? "#EEF2FF" : "#1E293B"; // texto legible sobre la marca
            t.Neutrals = new List<string> { textDark, IsNearWhite(background) ? "#FFFFFF" : background };
            t.Success = NamedProp("success", "green") ?? t.Success;
            t.Warning = NamedProp("warning", "amber", "yellow") ?? t.Warning;
            t.Danger = NamedProp("danger", "error", "red") ?? t.Danger;
            t.Accent = NamedProp("info", "cyan", "teal") ?? t.Accent;

            plan.Notes.Add($"colores: primary={primary}, secondary={secondary}, bg={background}, text={textDark} (ranked top: {string.Join(",", ranked.Take(6))})");
        }

        // ── Tipografía / radius / shadow ─────────────────────────────────────
        private static void ExtractTypography(string css, TemplatePlan plan)
        {
            string font = null;
            // 1) Preferir custom prop de marca: --font-xxx: Outfit, sans-serif  (TailAdmin: --font-outfit)
            var cp = Regex.Match(css, "--font-[\\w-]*\\s*:\\s*([\\w \"'-]+?)[,;}]", RegexOptions.IgnoreCase);
            if (cp.Success) font = FirstFamily(cp.Groups[1].Value);
            // 2) Si no, primer font-family que NO sea un reset/genérico
            if (font == null)
            {
                foreach (Match m in Regex.Matches(css, "font-family\\s*:\\s*([^;}]+)", RegexOptions.IgnoreCase))
                {
                    var fam = FirstFamily(m.Groups[1].Value);
                    if (fam != null && !IsGenericFont(fam)) { font = fam; break; }
                }
            }
            if (font == null) return;
            plan.Tokens.FontFamily = font;
            // Cargar la fuente desde Google Fonts (web font). Si es font de sistema, igual no molesta.
            string fam2 = font.Replace(' ', '+');
            plan.Tokens.FontImportUrl =
                $"https://fonts.googleapis.com/css2?family={fam2}:wght@300;400;500;600;700&display=swap";
            plan.Notes.Add($"font={font}");
        }

        private static string FirstFamily(string raw)
        {
            var first = (raw ?? "").Split(',')[0].Trim().Trim('"', '\'');
            if (first.Length == 0 || first.StartsWith("var")) return null;
            return first;
        }
        private static bool IsGenericFont(string f)
        {
            string l = f.ToLowerInvariant();
            return l.Contains("helvetica") || l.Contains("arial") || l == "sans-serif" || l == "serif"
                || l.Contains("monospace") || l.Contains("consolas") || l.Contains("monaco")
                || l.Contains("swiper") || l.Contains("system-ui") || l.Contains("ubuntu mono");
        }

        private static void ExtractRadiusShadow(string css, TemplatePlan plan)
        {
            var radii = Regex.Matches(css, "border-radius\\s*:\\s*([0-9]+(?:px|rem))", RegexOptions.IgnoreCase)
                .Cast<Match>().Select(x => x.Groups[1].Value)
                .GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            if (radii != null) plan.Tokens.Radius = radii;

            var shadow = Regex.Match(css, "box-shadow\\s*:\\s*([^;}!]+)", RegexOptions.IgnoreCase);
            if (shadow.Success) plan.Tokens.Shadow = shadow.Groups[1].Value.Trim();
        }

        // ── Layout / brand ───────────────────────────────────────────────────
        // Deriva la DISTRIBUCIÓN real del template desde el DOM (no fija). Devuelve un arquetipo:
        //   "topnav"          → sin sidebar: header full-width arriba + content debajo.
        //   "sidebar"         → sidebar full-height (izq) + header DENTRO del content (a su derecha). [TailAdmin]
        //   "topbar-sidebar"  → header full-width arriba + sidebar debajo (a la izq) + content.
        private static string DetectLayout(string html)
        {
            int aside = IndexOfTag(html, "aside");
            if (aside < 0) aside = Regex.Match(html, "class=\"[^\"]*(sidebar|side-nav|side-menu|side-bar)", RegexOptions.IgnoreCase).Index - 1;
            bool hasSidebar = aside >= 0;
            if (!hasSidebar) return "topnav";

            int asideClose = html.IndexOf("</aside>", aside < 0 ? 0 : aside, System.StringComparison.OrdinalIgnoreCase);
            int header = IndexOfTag(html, "header");

            // Header después de cerrar el <aside> → está en la columna de contenido (sidebar full-height).
            if (header >= 0 && asideClose >= 0 && header > asideClose) return "sidebar";
            // Header antes del <aside> → barra full-width arriba, sidebar debajo.
            if (header >= 0 && header < aside) return "topbar-sidebar";
            // Hay sidebar pero header ambiguo/ausente → asumir sidebar full-height (caso más común).
            return "sidebar";
        }

        private static int IndexOfTag(string html, string tag)
        {
            var m = Regex.Match(html, "<" + tag + "[\\s>]", RegexOptions.IgnoreCase);
            return m.Success ? m.Index : -1;
        }

        private static string DetectBrand(string html)
        {
            var t = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (t.Success)
            {
                var title = Regex.Replace(t.Groups[1].Value, "\\s+", " ").Trim();
                // recortar sufijos tipo " - Tailwind Admin Dashboard"
                var cut = title.Split(new[] { " - ", " | ", " — ", "::" }, StringSplitOptions.None)[0].Trim();
                if (cut.Length > 0) return cut.Length > 40 ? cut.Substring(0, 40) : cut;
            }
            return "GxBrain";
        }

        // ── Menú (del sidebar/nav del template), jerárquico ──────────────────
        private static void ExtractMenu(string html, TemplatePlan plan)
        {
            var aside = Regex.Match(html, "<aside.*?</aside>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            string block = aside.Success ? aside.Value
                : Regex.Match(html, "<nav.*?</nav>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Value;
            if (string.IsNullOrEmpty(block)) return;

            // Scan ORDENADO: un 'menu-item-text' abre un top; los 'menu-dropdown-item' siguientes
            // son sus hijos hasta el próximo top. (Patrón TailAdmin/Alpine y similares.)
            var rx = new Regex("(?<top>menu-item-text[^>]*>\\s*([^<]+?)\\s*<)|(?<sub>menu-dropdown-item[^>]*>\\s*([^<]+?)\\s*<)",
                RegexOptions.IgnoreCase);
            MenuNode current = null;
            var topSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in rx.Matches(block))
            {
                if (m.Groups["top"].Success)
                {
                    var label = Clean(m.Groups[2].Value);
                    if (label == null || !topSeen.Add(label)) { current = null; continue; }
                    current = new MenuNode { Title = label, Icon = IconFor(label) };
                    plan.Menu.Add(current);
                    if (plan.Menu.Count >= 14) break;
                }
                else if (m.Groups["sub"].Success && current != null && current.Children.Count < 8)
                {
                    var label = Clean(m.Groups[4].Value);
                    if (label != null) current.Children.Add(new MenuNode { Title = label, Icon = IconFor(label) });
                }
            }

            // Fallback: si no hubo patrón conocido, links planos del nav.
            if (plan.Menu.Count == 0)
            {
                foreach (Match m in Regex.Matches(block, "<a\\b[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                {
                    var label = Clean(StripTags(m.Groups[1].Value));
                    if (label == null || !topSeen.Add(label)) continue;
                    plan.Menu.Add(new MenuNode { Title = label, Icon = IconFor(label) });
                    if (plan.Menu.Count >= 12) break;
                }
            }
        }

        private static string Clean(string raw)
        {
            var s = Regex.Replace(raw ?? "", "\\s+", " ").Trim();
            s = Regex.Replace(s, "\\s+New$", "", RegexOptions.IgnoreCase).Trim(); // quitar badge "New"
            if (s.Length < 2 || s.Length > 24 || !Regex.IsMatch(s, "[A-Za-z]")) return null;
            return s;
        }

        /// <summary>Mapea una etiqueta de menú a un icono FontAwesome (keyword → fa). Fallback genérico.</summary>
        private static string IconFor(string label)
        {
            string l = (label ?? "").ToLowerInvariant();
            var map = new (string key, string icon)[]
            {
                ("dashboard","fas fa-gauge"), ("home","fas fa-house"), ("ecommerce","fas fa-cart-shopping"),
                ("commerce","fas fa-cart-shopping"), ("product","fas fa-box"), ("order","fas fa-receipt"),
                ("invoice","fas fa-file-invoice"), ("billing","fas fa-file-invoice-dollar"),
                ("transaction","fas fa-money-bill-transfer"), ("sale","fas fa-chart-line"),
                ("analytic","fas fa-chart-pie"), ("chart","fas fa-chart-column"), ("report","fas fa-chart-pie"),
                ("calendar","fas fa-calendar"), ("profile","fas fa-user"), ("user","fas fa-users"),
                ("customer","fas fa-users"), ("task","fas fa-list-check"), ("kanban","fas fa-table-columns"),
                ("form","fas fa-keyboard"), ("table","fas fa-table"), ("page","fas fa-file-lines"),
                ("layout","fas fa-table-cells"), ("chat","fas fa-comments"), ("email","fas fa-envelope"),
                ("mail","fas fa-envelope"), ("ticket","fas fa-ticket"), ("support","fas fa-headset"),
                ("map","fas fa-map"), ("setting","fas fa-gear"), ("config","fas fa-gear"),
                ("auth","fas fa-lock"), ("login","fas fa-right-to-bracket"), ("ai","fas fa-robot"),
                ("crm","fas fa-handshake"), ("stock","fas fa-warehouse"), ("logistic","fas fa-truck"),
                ("finance","fas fa-coins"), ("marketing","fas fa-bullhorn"), ("file","fas fa-folder"),
                ("ui","fas fa-shapes"), ("element","fas fa-shapes"), ("saas","fas fa-cloud"),
            };
            foreach (var (key, icon) in map) if (l.Contains(key)) return icon;
            return "fas fa-circle";
        }

        // ── Componentes (best-effort: el HTML estático rara vez tiene los datos) ─
        private static void ExtractCards(string html, TemplatePlan plan)
        {
            // Heurística: bloques con class ~ stat/metric/card que contengan un número + una etiqueta.
            var icons = new[] { "fas fa-chart-line", "fas fa-users", "fas fa-shopping-cart", "fas fa-dollar-sign" };
            int idx = 0;
            foreach (Match m in Regex.Matches(html,
                "<div[^>]*class=\"[^\"]*(?:stat|metric|card)[^\"]*\"[^>]*>(.*?)</div>",
                RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                if (plan.Cards.Count >= 4) break;
                var inner = StripTags(m.Groups[1].Value);
                var num = Regex.Match(inner, "(\\$?\\d[\\d.,]*\\s?[%kKmM]?)");
                if (!num.Success) continue;
                var label = Regex.Replace(inner.Replace(num.Value, " "), "\\s+", " ").Trim();
                if (label.Length < 2) continue;
                if (label.Length > 24) label = label.Substring(0, 24).Trim();
                plan.Cards.Add($"{label}:{num.Value.Trim()}::{icons[idx % icons.Length]}");
                idx++;
            }
        }

        private static void ExtractTable(string html, TemplatePlan plan)
        {
            var table = Regex.Match(html, "<table[^>]*>(.*?)</table>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!table.Success) return;
            foreach (Match tr in Regex.Matches(table.Groups[1].Value, "<tr[^>]*>(.*?)</tr>",
                         RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                if (plan.TableRows.Count >= 5) break;
                var cells = Regex.Matches(tr.Groups[1].Value, "<td[^>]*>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                    .Cast<Match>().Select(c => Regex.Replace(StripTags(c.Groups[1].Value), "\\s+", " ").Trim())
                    .Where(s => s.Length > 0).Take(4).ToList();
                if (cells.Count >= 2) plan.TableRows.Add(string.Join("|", cells));
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────
        private static string StripTags(string s) =>
            Regex.Replace(s ?? "", "<[^>]+>", " ");

        private static string NormHex(string hex)
        {
            hex = hex.Trim();
            if (hex.Length == 4) // #abc → #aabbcc
                hex = "#" + hex[1] + hex[1] + hex[2] + hex[2] + hex[3] + hex[3];
            return hex.ToUpperInvariant();
        }

        private static string RgbToHex(string inner)
        {
            var parts = inner.Split(new[] { ',', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return null;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) return null;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)) return null;
            if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)) return null;
            return $"#{r:X2}{g:X2}{b:X2}";
        }

        private static Color C(string hex)
        {
            try { return ColorTranslator.FromHtml(hex); } catch { return Color.Gray; }
        }
        private static double L(string hex) { var c = C(hex); return (Math.Max(c.R, Math.Max(c.G, c.B)) + Math.Min(c.R, Math.Min(c.G, c.B))) / 510.0; }
        private static double Sat(string hex)
        {
            var c = C(hex); double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            if (max <= 0) return 0; return (max - min) / max;
        }
        private static bool IsNearWhite(string hex) => L(hex) > 0.95;
        private static bool IsNearWhiteOrBlack(string hex) { var l = L(hex); return l > 0.95 || l < 0.06; }

        private static int Clamp(double v) => (int)Math.Max(0, Math.Min(255, v));
        private static string Darken(string hex, double f)
        {
            var c = C(hex);
            return $"#{Clamp(c.R * f):X2}{Clamp(c.G * f):X2}{Clamp(c.B * f):X2}";
        }
    }
}
