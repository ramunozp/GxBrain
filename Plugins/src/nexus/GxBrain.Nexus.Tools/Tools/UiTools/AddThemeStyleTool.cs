using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #23 — Agrega estilos a un Theme. ThemeStyle tiene ctor privado y ThemeStyleCollection.Add
    /// requiere un ThemeStyle no construible directamente. Vía válida (reflexión 18.15.13):
    /// ThemeStylesPart.ImportCss(css) crea los estilos desde texto CSS.
    /// </summary>
    public class AddThemeStyleTool : KbToolBase
    {
        public override string Name => "add_theme_style";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "Theme" };

        public override string Description =>
            "Agrega estilos a un Theme importando un fragmento CSS (ThemeStylesPart.ImportCss). " +
            "Cada selector del CSS se vuelve un estilo del Theme.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del Theme"),
            Required("css",        "string",
                "Fragmento CSS a importar. Ej: \".MiClase { color: #FF0000; font-weight: bold; }\"")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string css  = GetString(parameters, "css");

            Log.Info($"[Sesión {session.SessionId}] add_theme_style '{name}' (ImportCss, {css?.Length ?? 0} chars).");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, "Theme");
                if (obj == null)
                    return ToolResult.Fail($"Theme '{name}' no encontrado en la KB.");

                var part = obj.Parts.Get<ThemeStylesPart>();
                if (part == null)
                    return ToolResult.Fail($"Theme '{name}' sin ThemeStylesPart.");

                part.ImportCss(css);
                var imported = part.GetCssSource(); // lo que tiene que quedar guardado
                obj.Save();

                var diff = ReadBackText.Missing("estilos", imported,
                    Reread(model, obj).Parts.Get<ThemeStylesPart>()?.GetCssSource());
                if (diff != null)
                    return ReadBackFailed($"el CSS del Theme '{name}'", diff);

                Log.Info($"CSS importado al Theme '{name}'.");
                return ToolResult.Ok(new { objectName = name, importedCssLength = css?.Length ?? 0 });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_theme_style '{name}'. CSS intentado:\n{AttemptPreview(css)}", ex);
                return ToolResult.Fail(BuildSaveError($"importar CSS en Theme '{name}'", ex));
            }
        }
    }
}
