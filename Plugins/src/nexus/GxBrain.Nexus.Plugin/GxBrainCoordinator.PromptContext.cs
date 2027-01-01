using System;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Plugin
{
    // Piezas del armado de contexto compartidas entre el chat interno y get_context de clientes externos.
    public partial class GxBrainCoordinator
    {
        // Best-effort: si no hay KB activa o falla la lectura, se sigue sin el bloque.
        private string BuildKbLimitsBlockSafe()
        {
            try { return KbToolBase.BuildKbLimitsContextBlock(); }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] BuildKbLimitsContextBlock falló: " + ex.Message);
                return null;
            }
        }

        private static string PrependKbLimits(string kbLimits, string markdown)
        {
            return string.IsNullOrEmpty(kbLimits) ? markdown : kbLimits + "\n\n" + (markdown ?? "");
        }

        // get_context solo entrega Markdown, por eso los límites van antepuestos ahí.
        private ContextEnvelope WithKbLimits(ContextEnvelope env)
        {
            if (env == null) return null;
            var kbLimits = BuildKbLimitsBlockSafe();
            if (string.IsNullOrEmpty(kbLimits)) return env;
            var markdown = PrependKbLimits(kbLimits, env.Markdown);
            var bytes = System.Text.Encoding.UTF8.GetByteCount(markdown);
            var tokens = env.TotalTokensEstim + kbLimits.Length / 4;
            return new ContextEnvelope(env.DetectedObject, bytes, tokens, env.Sections, markdown,
                PrependKbLimits(kbLimits, env.StableMarkdown), env.FreshMarkdown);
        }

        private string NewClassifySessionId()
        {
            return (_chatSessionId ?? _session.SessionId) + "::context-classify::" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }
    }
}
