using System;
using System.Collections.Generic;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Dump (solo lectura) del source de un Design System Object: DesignTokens + DesignStyles + DesignElements.
    /// Sirve para aprender el lenguaje DSO real de la KB. NO modifica nada.
    /// </summary>
    public class DumpDsoTool : KbToolBase
    {
        public override string Name => "dump_dso";
        public override string Description =>
            "Vuelca al log el source de un DSO (DesignTokens + DesignStyles + DesignElements). Solo lectura.";
        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name", "string", "Nombre del Design System Object (DSO)"));

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
        {
#if GX16
            return ToolResult.Fail(Gx16.Gx16Support.DesignSystemUnavailable);
#else
            string name = GetString(p, "name");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, "DesignSystem");
                if (obj == null) return ToolResult.Fail($"DSO '{name}' no encontrado. Usa list_dsos.");

                string tokens   = obj.Parts.Get<DesignTokensPart>()?.Source ?? string.Empty;
                string styles   = obj.Parts.Get<DesignStylesPart>()?.Source ?? string.Empty;
                string elements = obj.Parts.Get<DesignElementsPart>()?.Source ?? string.Empty;

                Log.Info($"[DSO dump] {name}:\r\n===DSOTOKENS-BEGIN===\r\n{tokens}\r\n===DSOTOKENS-END===\r\n" +
                         $"===DSOSTYLES-BEGIN===\r\n{styles}\r\n===DSOSTYLES-END===\r\n" +
                         $"===DSOELEMENTS-BEGIN===\r\n{elements}\r\n===DSOELEMENTS-END===");

                return ToolResult.Ok(new
                {
                    name,
                    tokensLength   = tokens.Length,
                    stylesLength   = styles.Length,
                    elementsLength = elements.Length,
                    note = "Source volcado al log (marcadores DSOTOKENS/DSOSTYLES/DSOELEMENTS)."
                });
            }
            catch (Exception ex) { Log.Error($"Error en dump_dso '{name}'.", ex); throw; }
#endif
        }
    }
}
