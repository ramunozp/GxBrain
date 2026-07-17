using System;
using System.Collections.Generic;
using System.Drawing;
using Artech.Genexus.Common.Objects.Themes;
using Artech.Genexus.Common.Objects.Themes.CustomTypes;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxTheme = Artech.Genexus.Common.Objects.Theme;
using GxColorPalette = Artech.Genexus.Common.Objects.ColorPalette;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #23 (colores) — Agrega un color a la paleta de un Theme.
    /// API real 18.15.13 (reflexión): ThemeColorsPart.PaletteColors.Add(
    ///   new PaletteColor(id, name, new ColorType2(System.Drawing.Color))).
    /// </summary>
    public class AddThemeColorTool : KbToolBase
    {
        public override string Name => "add_theme_color";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "Theme" };

        public override string Description =>
            "Agrega un color con nombre a la paleta de un Theme (ThemeColorsPart.PaletteColors). " +
            "El color se da en hex (#RRGGBB).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del Theme"),
            Required("colorName",  "string", "Nombre del color de paleta"),
            Required("colorHex",   "string", "Color en hex. Ej: #0078D7")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string colorName = GetString(parameters, "colorName");
            string hex       = GetString(parameters, "colorHex");

            Log.Info($"[Sesión {session.SessionId}] add_theme_color '{name}': {colorName}={hex}");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var theme = FindObject(model, name, "Theme") as GxTheme;
                if (theme == null)
                    return ToolResult.Fail($"Theme '{name}' no encontrado en la KB.");

                Color color;
                try { color = ColorTranslator.FromHtml(hex); }
                catch (Exception exHex)
                {
                    Log.Warn($"Color hex inválido '{hex}': {exHex.Message}");
                    return ToolResult.Fail($"Color hex inválido: '{hex}'. Use formato #RRGGBB (ej: #0078D7).");
                }

                // Las palette colors viven en un objeto ColorPalette separado, referenciado por
                // Theme.ColorPalette → ColorPalette.ThemeColors.PaletteColors. En un theme nuevo
                // ColorPalette es null → hay que crearlo y cablearlo.
                var palette = theme.ColorPalette;
                bool createdPalette = false;
                if (palette == null)
                {
                    palette = GxColorPalette.Create(model);
                    palette.Name = theme.Name + "Palette";
                    palette.Save();
                    theme.ColorPalette = palette;
                    theme.Save();
                    createdPalette = true;
                    Log.Info($"ColorPalette '{palette.Name}' creado y asociado al Theme '{name}'.");
                }

                var colorsPart = palette.ThemeColors;
                if (colorsPart == null)
                    return ToolResult.Fail($"ColorPalette del Theme '{name}' sin ThemeColors.");

                int id = colorsPart.PaletteColors.Count + 1;
                colorsPart.PaletteColors.Add(new PaletteColor(id, colorName, new ColorType2(color)));
                palette.Save();

                Log.Info($"Color '{colorName}'={hex} agregado a la paleta del Theme '{name}'.");
                return ToolResult.Ok(new { objectName = name, colorName, colorHex = hex, id, paletteCreated = createdPalette });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_theme_color '{name}'. Intentado: colorName='{colorName}' colorHex='{hex}'.", ex);
                throw;
            }
        }
    }
}
