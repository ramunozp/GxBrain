using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Arma el contexto final por prompt juntando las partes NO vacías, cada una con su encabezado.
    /// Lógica pura — el slice "según el chat".
    /// </summary>
    public static class ContextAssembler
    {
        public static string Assemble(ContextAssemblyInput input)
        {
            var sb = new StringBuilder();
            Append(sb, null,                            input?.SystemPrompt);
            Append(sb, "## Mapa de la KB",              input?.KbManifestSummary);
            Append(sb, "## Referencia Universal (RAG)", input?.UniversalRag);
            Append(sb, "## Guía Universal (Skills)",   input?.UniversalSkill);
            Append(sb, "## Referencia (RAG tipo)",     input?.Rag);
            Append(sb, "## Guía del tipo (Skill)",     input?.TypeSkill);
            Append(sb, "## Referencia (RAG objetos de la fase)", input?.PhaseObjectsRag);
            Append(sb, "## Referencia (RAG mencionado)", input?.MentionedRag);
            Append(sb, "## Guía (Skills mencionados)", input?.MentionedSkill);
            Append(sb, "## Definiciones reales de SDT (KB)", input?.SdtDefinitions);
            Append(sb, "## Reglas aprendidas de errores reales", input?.LearnedErrors);
            Append(sb, "## Contenido del objeto",      input?.ObjectContent);
            Append(sb, "## Patrón del objeto (WW+/patrones)", input?.PatternContext);
            Append(sb, "## Historial",                 input?.History);
            return sb.ToString().TrimEnd();
        }

        // Subconjunto ESTABLE: depende solo del tipo de objeto detectado, tono, cantidad de tools y
        // mensaje N — nada de esto cambia entre turnos consecutivos que siguen editando el mismo tipo
        // de objeto. El llamador (GxBrainCoordinator) lo manda como StaticContext: OpenCodeHttpClient lo
        // inyecta una sola vez por combinación de CONTENIDO (hash), no en cada turno — evita que la
        // sesión de opencode acumule N copias casi idénticas de este bloque a medida que la
        // conversación avanza (bug real, verificado en log 2026-07-19: noReply acumulando ~95K chars).
        public static string AssembleStable(ContextAssemblyInput input)
        {
            var sb = new StringBuilder();
            Append(sb, null,                            input?.SystemPrompt);
            Append(sb, "## Mapa de la KB",              input?.KbManifestSummary);
            Append(sb, "## Referencia Universal (RAG)", input?.UniversalRag);
            Append(sb, "## Guía Universal (Skills)",   input?.UniversalSkill);
            Append(sb, "## Referencia (RAG tipo)",     input?.Rag);
            Append(sb, "## Guía del tipo (Skill)",     input?.TypeSkill);
            return sb.ToString().TrimEnd();
        }

        // Subconjunto FRESCO: depende del prompt puntual (objeto en foco, menciones, fase activa) o del
        // historial acumulado — tiene que mandarse SIEMPRE, en cada turno, sin dedup.
        public static string AssembleFresh(ContextAssemblyInput input)
        {
            var sb = new StringBuilder();
            Append(sb, "## Referencia (RAG objetos de la fase)", input?.PhaseObjectsRag);
            Append(sb, "## Referencia (RAG mencionado)", input?.MentionedRag);
            Append(sb, "## Guía (Skills mencionados)", input?.MentionedSkill);
            Append(sb, "## Definiciones reales de SDT (KB)", input?.SdtDefinitions);
            Append(sb, "## Reglas aprendidas de errores reales", input?.LearnedErrors);
            Append(sb, "## Contenido del objeto",      input?.ObjectContent);
            Append(sb, "## Patrón del objeto (WW+/patrones)", input?.PatternContext);
            Append(sb, "## Historial",                 input?.History);
            return sb.ToString().TrimEnd();
        }

        private static void Append(StringBuilder sb, string header, string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            if (header != null) sb.AppendLine(header);
            sb.AppendLine(body.Trim());
            sb.AppendLine();
        }
    }
}
