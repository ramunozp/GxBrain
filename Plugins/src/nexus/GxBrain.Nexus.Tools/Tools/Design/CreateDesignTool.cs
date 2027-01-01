using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Crea un Design System Object (DSO) — el objeto MODERNO de estilos (NO el Theme obsoleto).
    /// Setea DesignTokens.Source + DesignStyles.Source con el lenguaje DSO real (importa UnanimoWeb).
    /// Idempotente: si el DSO ya existe, actualiza sus parts. Además escribe manifiesto JSON + doc.
    /// </summary>
    public class CreateDesignTool : KbToolBase
    {
        public override string Name => "create_design";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Crea/actualiza un Design System Object (DSO) propio a partir de tokens de una plantilla: " +
            "DesignTokens + DesignStyles (importa UnanimoWeb) + manifiesto JSON + doc. Idempotente (sobrescribe si existe).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name",   "string", "Nombre del DSO a crear (ej: DSO_TailAdmin)"),
            Optional("source", "string", "URL/origen de la plantilla", ""),
            Required("tokensJson", "string",
                "JSON de tokens: {primary, secondary, accent, success, warning, danger, info, neutrals[], fontFamily, radius, shadow, spacingBase}"),
            Optional("baseLibrary", "string",
                "DSO base a importar (debe existir en la KB). Default: GeneXusUnanimo.UnanimoWeb. Usa list_dsos para ver los disponibles.",
                "GeneXusUnanimo.UnanimoWeb")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
            string name       = GetString(parameters, "name");
            string source     = GetString(parameters, "source", "");
            string tokensJson  = GetString(parameters, "tokensJson");

            Log.Info($"[Sesión {session.SessionId}] create_design (DSO) '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                DesignTokenSet tokens;
                try { tokens = DesignTokenSet.Parse(tokensJson); }
                catch (Exception ex) { Log.Warn($"tokensJson inválido: {ex.Message}"); return ToolResult.Fail("tokensJson inválido (JSON malformado)."); }

                // Idempotente: reusa el DSO si existe (actualiza tokens+styles), o lo crea.
                var ds = FindObject(model, name, "DesignSystem") as DesignSystem;
                bool updated = ds != null;
                if (ds == null)
                {
                    ds = DesignSystem.Create(model);
                    ds.Name = name;
                }
                ds.Description = $"{Import.ImporterMarkers.DsoDescriptionPrefix} {source}";

                var stylesPart = ds.Parts.Get<DesignStylesPart>();
                var tokensPart = ds.Parts.Get<DesignTokensPart>();
                if (stylesPart == null || tokensPart == null)
                    return ToolResult.Fail("El DesignSystem no expuso DesignStyles/DesignTokens.");

                tokensPart.Source = DesignSystemSource.BuildTokens(name, tokens);
                stylesPart.Source = DesignSystemSource.BuildStyles(name, null, tokens.IconCssUrl, tokens.FontImportUrl);

                ds.Save();

                var saved = Reread(model, ds);
                var diff = new ReadBackDiff()
                    .Note(ReadBackText.Missing("tokens", tokensPart.Source, saved.Parts.Get<DesignTokensPart>()?.Source))
                    .Note(ReadBackText.Missing("estilos", stylesPart.Source, saved.Parts.Get<DesignStylesPart>()?.Source))
                    .Result;
                if (diff != null)
                    // En un DSO existente no se guardó el contenido previo: solo se borra el recién creado.
                    return ReadBackFailed($"el DSO '{name}'", diff, updated ? (Action)null : () => ds.Delete());

                // Manifiesto + doc (descubrible por el LLM)
                var manifest = DesignManifest.Build(name, source, "UnanimoWeb", tokens);
                DesignStore.Save(manifest, DesignDocRenderer.Render(manifest));

                Log.Info($"create_design (DSO) '{name}' OK ({(updated ? "actualizado" : "creado")}).");
                return ToolResult.Ok(new
                {
                    name, source, type = "DesignSystem", updated, baseLibrary = DesignSystemSource.BaseLibrary,
                    classCount = manifest.Classes.Count
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en create_design (DSO) '{name}'. Intentado: source='{source}' tokensJson:\n{AttemptPreview(tokensJson)}", ex);
                return ToolResult.Fail(BuildSaveError($"crear el DSO '{name}'", ex));
            }
#endif
        }
    }
}
