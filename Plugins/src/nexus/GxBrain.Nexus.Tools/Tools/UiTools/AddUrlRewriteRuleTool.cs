using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #15 — Agrega una regla a un objeto URL Rewrite. Las reglas NO van por RulesPart:
    /// viven en UrlRewriteSourcePart.Source (texto con grammar propia). Formato de regla:
    /// "&lt;friendly&gt; =&gt; &lt;ObjetoWeb&gt;;"  (ej: "GxTest =&gt; GxTest_WebPanel;").
    /// </summary>
    public class AddUrlRewriteRuleTool : KbToolBase
    {
        public override string Name => "add_urlrewrite_rule";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "URLRewrite" };

        public override string Description =>
            "Agrega una regla de reescritura a un objeto URL Rewrite (UrlRewriteSourcePart.Source). " +
            "Formato: '<friendly> => <ObjetoWeb>;'. Ej: friendly 'GxTest' → objeto 'GxTest_WebPanel'.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string", "Nombre del objeto URL Rewrite"),
            Required("friendlyName",  "string", "Nombre amigable que aparece en la URL"),
            Required("targetObject",  "string", "Objeto web destino (ej: GxTest_WebPanel)")
        );

#if !GX16
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            var model = GetCurrentModel();
            var part = (model == null ? null : FindObject(model, name, "URLRewrite"))?.Parts.Get<UrlRewriteSourcePart>();
            if (part == null) return null;
            var old = part.Source;

            return new UndoState(() =>
            {
                var obj = FindObject(GetCurrentModel(), name, "URLRewrite");
                var current = obj?.Parts.Get<UrlRewriteSourcePart>();
                if (current == null) return ToolResult.Fail($"URLRewrite '{name}' no encontrado: no se repuso.");
                if (current.Source != old)
                {
                    current.Source = old;
                    obj.Save();
                }
                return ToolResult.Ok(new { objectName = name, restored = true });
            });
        }
#endif

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name     = GetString(parameters, "objectName");
            string friendly = GetString(parameters, "friendlyName");
            string target   = GetString(parameters, "targetObject");

#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.UrlRewriteUnavailable);
#else
            Log.Info($"[Sesión {session.SessionId}] add_urlrewrite_rule '{name}': {friendly} => {target}");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, "URLRewrite");
                if (obj == null)
                    return ToolResult.Fail($"URLRewrite '{name}' no encontrado en la KB.");

                var part = obj.Parts.Get<UrlRewriteSourcePart>();
                if (part == null)
                    return ToolResult.Fail($"URLRewrite '{name}' sin UrlRewriteSourcePart.");

                string rule     = $"{friendly} => {target};";
                string existing = part.Source ?? string.Empty;
                part.Source = string.IsNullOrWhiteSpace(existing)
                    ? rule
                    : existing.TrimEnd() + "\r\n" + rule;
                obj.Save();
                var diff = ReadBackText.Missing("regla", rule, Reread(model, obj).Parts.Get<UrlRewriteSourcePart>()?.Source);
                if (diff != null)
                    return ReadBackFailed($"las reglas de URLRewrite '{name}'", diff,
                        () => { part.Source = existing; obj.Save(); });

                Log.Info($"Regla agregada a URLRewrite '{name}': {rule}");
                return ToolResult.Ok(new { objectName = name, rule });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_urlrewrite_rule '{name}'. Regla intentada: '{friendly} => {target};'", ex);
                return ToolResult.Fail(BuildSaveError($"guardar regla en URLRewrite '{name}'", ex));
            }
#endif
        }
    }
}
