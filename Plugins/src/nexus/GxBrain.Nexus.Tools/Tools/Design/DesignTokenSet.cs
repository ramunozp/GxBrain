using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Tokens de diseño. Por defecto = paleta de marca GxBrain (teoría del color: índigo de marca +
    /// neutros slate fríos + acento cyan análogo → esquema frío coherente, contraste accesible).
    /// Primary es el color de marca de TOOLBAR + MENÚ (mismo color) y botones; on-primary el texto
    /// sobre ellos. El LLM puede sobrescribir todo desde la plantilla importada (Parse).
    /// </summary>
    public class DesignTokenSet
    {
        // OJO mapeo Unanimo (verificado en Unanimo_Tokens.css): la TOOLBAR y el MENÚ usan el token
        // 'secondary' (sidebar-bg/header-bg = var(secondary)); 'primary' es el color de ACCIÓN
        // (botones/links). Por eso la marca (color dominante toolbar+menú) va en Secondary, no Primary.
        public string Primary     { get; set; } = "#4F46E5"; // índigo-600: acción (botones, links, separadores)
        public string Secondary   { get; set; } = "#312E81"; // índigo-900: MARCA → toolbar + menú (mismo color)
        public string OnSecondary { get; set; } = "#EEF2FF"; // texto/iconos sobre toolbar + menú
        public string Accent      { get; set; } = "#06B6D4"; // cyan: highlights
        public string Success     { get; set; } = "#16A34A";
        public string Warning     { get; set; } = "#D97706";
        public string Danger      { get; set; } = "#DC2626";
        public string Info        { get; set; } = "#0EA5E9";
        // Neutrals[0] = texto del cuerpo (on-background), Neutrals[last] = superficie (cards).
        public List<string> Neutrals { get; set; } = new List<string> { "#1E293B", "#FFFFFF" };
        public string FontFamily  { get; set; } = "Inter, sans-serif";
        public string Radius      { get; set; } = "8px";
        public string Shadow      { get; set; } = "0 1px 3px rgba(0,0,0,0.12)";
        public string SpacingBase { get; set; } = "8px";
        // CSS externo de iconos (FontAwesome). GeneXus base + Unanimo NO bundlean FA; el DSO lo
        // importa por URL (@import "url";) para que rendericen los iconos fas/far/fab del sidebar + cards.
        public string IconCssUrl  { get; set; } = "https://cdnjs.cloudflare.com/ajax/libs/font-awesome/6.5.1/css/all.min.css";
        // CSS de la fuente (Google Fonts) del template — se @importa en el DSO para que cargue.
        public string FontImportUrl { get; set; } = "";

        public static DesignTokenSet Parse(string json)
        {
            var t = new DesignTokenSet();
            if (string.IsNullOrWhiteSpace(json)) return t;
            var o = JObject.Parse(json);
            t.Primary     = (string)o["primary"]     ?? t.Primary;
            t.Secondary   = (string)o["secondary"]   ?? t.Secondary;
            t.OnSecondary = (string)o["onSecondary"] ?? t.OnSecondary;
            t.Accent      = (string)o["accent"]      ?? t.Accent;
            t.Success     = (string)o["success"]     ?? t.Success;
            t.Warning     = (string)o["warning"]     ?? t.Warning;
            t.Danger      = (string)o["danger"]      ?? t.Danger;
            t.Info        = (string)o["info"]        ?? t.Info;
            t.IconCssUrl  = (string)o["iconCssUrl"]  ?? t.IconCssUrl;
            t.FontImportUrl = (string)o["fontImportUrl"] ?? t.FontImportUrl;
            t.FontFamily  = (string)o["fontFamily"]  ?? t.FontFamily;
            t.Radius      = (string)o["radius"]      ?? t.Radius;
            t.Shadow      = (string)o["shadow"]      ?? t.Shadow;
            t.SpacingBase = (string)o["spacingBase"] ?? t.SpacingBase;
            var neut = o["neutrals"] as JArray;
            if (neut != null && neut.Count > 0)
            {
                t.Neutrals = new List<string>();
                foreach (var n in neut) t.Neutrals.Add((string)n);
            }
            return t;
        }
    }
}
