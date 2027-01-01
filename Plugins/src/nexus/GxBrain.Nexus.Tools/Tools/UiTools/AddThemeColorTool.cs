using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Artech.Common;
using Artech.Genexus.Common.Objects.Themes;
using Artech.Genexus.Common.Objects.Themes.CustomTypes;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxTheme = Artech.Genexus.Common.Objects.Theme;
using GxThemeColor = Artech.Genexus.Common.Objects.ThemeColor;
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

        private static int CountColors(GxColorPalette palette, string colorName)
            => palette?.ThemeColors?.PaletteColors
                   .Count(c => string.Equals(c.Name, colorName, StringComparison.OrdinalIgnoreCase)) ?? 0;

        // Deshacer: marca como borrados los colores con ese nombre que la llamada agregó (los más nuevos).
        // Si la llamada creó la ColorPalette, la desasocia del Theme y la borra.
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string colorName = GetString(parameters, "colorName");
            var model = GetCurrentModel();
            var theme = model == null ? null : FindObject(model, name, "Theme") as GxTheme;
            if (theme == null) return null;
            bool paletteExisted = theme.ColorPalette != null;
            int before = CountColors(theme.ColorPalette, colorName);
            bool colorExisted = string.IsNullOrWhiteSpace(colorName) || GxThemeColor.Get(model, colorName) != null;

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, "Theme") as GxTheme;
                if (current == null) return ToolResult.Fail($"Theme '{name}' no encontrado: no se repuso.");
                var palette = current.ColorPalette;
                if (!paletteExisted)
                {
                    if (palette == null) return ToolResult.Ok(new { objectName = name, restored = true });
                    current.ColorPalette = null;
                    current.Save();
                    palette.Delete();
                    // El color es un objeto global aparte: borrar la paleta no lo borra.
                    var color = colorExisted ? null : GxThemeColor.Get(GetCurrentModel(), colorName);
                    if (color != null && !color.GetReferencesTo().Any()) color.Delete();
                    return ToolResult.Ok(new { objectName = name, paletteRemoved = true });
                }
                if (palette?.ThemeColors == null)
                    return ToolResult.Fail($"ColorPalette del Theme '{name}' no disponible: no se repuso '{colorName}'.");

                var colorsPart = palette.ThemeColors;
                var matching = colorsPart.PaletteColors
                    .Where(c => string.Equals(c.Name, colorName, StringComparison.OrdinalIgnoreCase)).ToList();
                var extra = UndoSurplus.Newest(matching, UndoSurplus.Added(before, matching.Count));
                if (extra.Count == 0) return ToolResult.Ok(new { objectName = name, removedColors = 0 });
                foreach (var color in extra) color.Mode = Mode.Deleted;
                colorsPart.Dirty = true;
                palette.Save();
                return ToolResult.Ok(new { objectName = name, removedColors = extra.Count });
            });
        }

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

                // El SDK solo crea el ThemeColor de las entradas en Mode.Inserted (al guardar les pone su Id
                // real) y la colección no marca la parte como modificada por sí sola.
                // El nombre es único en la KB: si otra paleta ya lo usa, se comparte ese ThemeColor.
                var existing = GxThemeColor.Get(model, colorName);
                var paletteColor = existing != null
                    ? new PaletteColor(existing.Id, existing.Name, new ColorType2(color))
                    : new PaletteColor(colorsPart.NextTemporaryId(), colorName, new ColorType2(color)) { Mode = Mode.Inserted };
                colorsPart.PaletteColors.Add(paletteColor);
                colorsPart.Dirty = true;
                palette.Save();
                if (paletteColor.Mode == Mode.Inserted)
                    return ToolResult.Fail($"GeneXus guardó la paleta pero no creó el color '{colorName}'.");
                int id = paletteColor.Id;

                var saved = ((GxTheme)Reread(model, theme)).ColorPalette?.ThemeColors?.PaletteColors
                    .FirstOrDefault(c => string.Equals(c.Name, colorName, StringComparison.OrdinalIgnoreCase));
                var diff = new ReadBackDiff()
                    .Note(saved == null ? "el color no quedó en la paleta del Theme" : null);
                if (saved != null) diff.Add("color", color.ToArgb(), saved.Color?.Color.ToArgb());
                if (diff.Result != null)
                    return ReadBackFailed($"el color '{colorName}' del Theme '{name}'", diff.Result);

                Log.Info($"Color '{colorName}'={hex} agregado a la paleta del Theme '{name}'.");
                return ToolResult.Ok(new { objectName = name, colorName, colorHex = hex, id, paletteCreated = createdPalette });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_theme_color '{name}'. Intentado: colorName='{colorName}' colorHex='{hex}'.", ex);
                return ToolResult.Fail(BuildSaveError($"agregar el color '{colorName}' al Theme '{name}'", ex));
            }
        }
    }
}
